using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.PlayerLoop;

namespace TARS.Core
{
    public enum FixedPhase
    {
        Steer,
        Body,
        Host,
        Limb,
        Rope
    }

    public enum FramePhase
    {
        Feed,
        Present
    }

    public interface IFixedStep
    {
        void FixedStep(float deltaTime);
    }

    public interface IFrameStep
    {
        void FrameStep(FramePhase phase, float deltaTime);
    }

    public static class SimulationLoop
    {
        private struct FixedSystem
        {
        }

        private struct FeedSystem
        {
        }

        private struct PresentSystem
        {
        }

        private sealed class Steps<T> where T : class
        {
            private readonly List<T> _items = new List<T>();
            private bool _running;
            private bool _hasGaps;

            public int Count => _items.Count;
            public T this[int index] => _items[index];

            public void Add(T item)
            {
                _items.Add(item);
            }

            public void Remove(T item)
            {
                int index = -1;
                for (int i = 0; i < _items.Count && index < 0; i++)
                {
                    if (ReferenceEquals(_items[i], item))
                        index = i;
                }
                if (index < 0) return;
                if (_running)
                {
                    _items[index] = null;
                    _hasGaps = true;
                    return;
                }
                int last = _items.Count - 1;
                _items[index] = _items[last];
                _items.RemoveAt(last);
            }

            public void Begin()
            {
                _running = true;
            }

            public void End()
            {
                _running = false;
                if (!_hasGaps) return;
                _hasGaps = false;
                int kept = 0;
                for (int i = 0; i < _items.Count; i++)
                {
                    if (_items[i] != null)
                        _items[kept++] = _items[i];
                }
                _items.RemoveRange(kept, _items.Count - kept);
            }

            public void Clear()
            {
                _items.Clear();
                _running = false;
                _hasGaps = false;
            }
        }

        private static readonly Steps<IFixedStep>[] _fixed = { new Steps<IFixedStep>(), new Steps<IFixedStep>(), new Steps<IFixedStep>(), new Steps<IFixedStep>(), new Steps<IFixedStep>() };
        private static readonly Steps<IFrameStep>[] _frame = { new Steps<IFrameStep>(), new Steps<IFrameStep>() };
        private static GravityFrame _gravity = GravityFrame.From(Vector3.zero, Vector3.up);

        public static GravityFrame Gravity => _gravity;

        public static void Add(FixedPhase phase, IFixedStep step)
        {
            _fixed[(int)phase].Add(step);
        }

        public static void Remove(FixedPhase phase, IFixedStep step)
        {
            _fixed[(int)phase].Remove(step);
        }

        public static void Add(FramePhase phase, IFrameStep step)
        {
            _frame[(int)phase].Add(step);
        }

        public static void Remove(FramePhase phase, IFrameStep step)
        {
            _frame[(int)phase].Remove(step);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Install()
        {
            for (int i = 0; i < _fixed.Length; i++)
                _fixed[i].Clear();
            for (int i = 0; i < _frame.Length; i++)
                _frame[i].Clear();
            PlayerLoopSystem loop = PlayerLoop.GetCurrentPlayerLoop();
            Insert(ref loop, typeof(FixedUpdate), typeof(FixedUpdate.ScriptRunBehaviourFixedUpdate), typeof(FixedSystem), RunFixed);
            Insert(ref loop, typeof(Update), typeof(Update.ScriptRunBehaviourUpdate), typeof(FeedSystem), RunFeed);
            Insert(ref loop, typeof(PreLateUpdate), typeof(PreLateUpdate.ScriptRunBehaviourLateUpdate), typeof(PresentSystem), RunPresent);
            PlayerLoop.SetPlayerLoop(loop);
        }

        private static void Insert(ref PlayerLoopSystem loop, Type phase, Type after, Type marker, PlayerLoopSystem.UpdateFunction update)
        {
            PlayerLoopSystem[] phases = loop.subSystemList;
            for (int i = 0; i < phases.Length; i++)
            {
                if (phases[i].type != phase) continue;
                List<PlayerLoopSystem> systems = new List<PlayerLoopSystem>(phases[i].subSystemList);
                systems.RemoveAll(system => system.type == marker);
                int anchor = systems.FindIndex(system => system.type == after);
                systems.Insert(anchor + 1, new PlayerLoopSystem { type = marker, updateDelegate = update });
                phases[i].subSystemList = systems.ToArray();
                return;
            }
        }

        private static void RunFixed()
        {
            float deltaTime = Time.fixedDeltaTime;
            _gravity = GravityFrame.World;
            for (int phase = 0; phase < _fixed.Length; phase++)
            {
                Steps<IFixedStep> steps = _fixed[phase];
                steps.Begin();
                for (int i = 0; i < steps.Count; i++)
                {
                    try
                    {
                        steps[i]?.FixedStep(deltaTime);
                    }
                    catch (Exception exception)
                    {
                        Debug.LogException(exception, steps[i] as UnityEngine.Object);
                    }
                }
                steps.End();
            }
        }

        private static void RunFeed()
        {
            RunFrame(FramePhase.Feed);
        }

        private static void RunPresent()
        {
            RunFrame(FramePhase.Present);
        }

        private static void RunFrame(FramePhase phase)
        {
            float deltaTime = Time.deltaTime;
            Steps<IFrameStep> steps = _frame[(int)phase];
            steps.Begin();
            for (int i = 0; i < steps.Count; i++)
            {
                try
                {
                    steps[i]?.FrameStep(phase, deltaTime);
                }
                catch (Exception exception)
                {
                    Debug.LogException(exception, steps[i] as UnityEngine.Object);
                }
            }
            steps.End();
        }
    }
}
