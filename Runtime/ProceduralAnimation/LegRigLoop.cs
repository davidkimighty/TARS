using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.PlayerLoop;

namespace TARS.ProceduralAnimation
{
    internal enum LegRigStage
    {
        PhysicsSample,
        FixedTick,
        AnimationTick,
        LateTick
    }

    internal static class LegRigLoop
    {
        private struct PhysicsSampleSystem
        {
        }

        private struct FixedTickSystem
        {
        }

        private struct AnimationTickSystem
        {
        }

        private struct LateTickSystem
        {
        }

        private const int BatchThreshold = 8;

        private static readonly List<LegRig> _rigs = new List<LegRig>();
        private static bool _running;
        private static bool _hasGaps;

        internal static void Add(LegRig rig)
        {
            if (rig.LoopIndex >= 0) return;
            rig.LoopIndex = _rigs.Count;
            _rigs.Add(rig);
        }

        internal static void Remove(LegRig rig)
        {
            int index = rig.LoopIndex;
            if (index < 0) return;
            rig.LoopIndex = -1;
            if (_running)
            {
                _rigs[index] = null;
                _hasGaps = true;
                return;
            }
            int last = _rigs.Count - 1;
            if (index < last)
            {
                _rigs[index] = _rigs[last];
                _rigs[index].LoopIndex = index;
            }
            _rigs.RemoveAt(last);
            if (last == 0)
                LegProbes.Dispose();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Install()
        {
            _rigs.Clear();
            _running = false;
            _hasGaps = false;
            LegProbes.Dispose();
            PlayerLoopSystem loop = PlayerLoop.GetCurrentPlayerLoop();
            Insert(ref loop, typeof(FixedUpdate), typeof(FixedUpdate.ScriptRunDelayedFixedFrameRate), true, typeof(PhysicsSampleSystem), SamplePhysics);
            Insert(ref loop, typeof(FixedUpdate), typeof(FixedUpdate.ScriptRunBehaviourFixedUpdate), true, typeof(FixedTickSystem), TickFixed);
            Insert(ref loop, typeof(Update), typeof(Update.ScriptRunDelayedDynamicFrameRate), true, typeof(AnimationTickSystem), TickAnimation);
            Insert(ref loop, typeof(PreLateUpdate), typeof(PreLateUpdate.ScriptRunBehaviourLateUpdate), false, typeof(LateTickSystem), TickLate);
            PlayerLoop.SetPlayerLoop(loop);
        }

        private static void Insert(ref PlayerLoopSystem loop, Type phase, Type anchor, bool after, Type marker, PlayerLoopSystem.UpdateFunction update)
        {
            PlayerLoopSystem[] phases = loop.subSystemList;
            for (int i = 0; i < phases.Length; i++)
            {
                if (phases[i].type != phase) continue;
                List<PlayerLoopSystem> systems = new List<PlayerLoopSystem>(phases[i].subSystemList);
                systems.RemoveAll(system => system.type == marker);
                int index = systems.FindIndex(system => system.type == anchor);
                systems.Insert(after ? index + 1 : index, new PlayerLoopSystem { type = marker, updateDelegate = update });
                phases[i].subSystemList = systems.ToArray();
                return;
            }
        }

        private static void SamplePhysics()
        {
            Run(LegRigStage.PhysicsSample, Time.fixedDeltaTime, Time.fixedUnscaledDeltaTime);
        }

        private static void TickFixed()
        {
            Run(LegRigStage.FixedTick, Time.fixedDeltaTime, Time.fixedUnscaledDeltaTime);
        }

        private static void TickAnimation()
        {
            Run(LegRigStage.AnimationTick, Time.deltaTime, Time.unscaledDeltaTime);
        }

        private static void TickLate()
        {
            Run(LegRigStage.LateTick, Time.deltaTime, Time.unscaledDeltaTime);
        }

        private static void Run(LegRigStage stage, float deltaTime, float unscaledDeltaTime)
        {
            bool batched = stage != LegRigStage.PhysicsSample && _rigs.Count >= BatchThreshold;
            _running = true;
            if (batched)
                LegProbes.Begin();
            for (int i = 0; i < _rigs.Count; i++)
            {
                LegRig rig = _rigs[i];
                if (rig is null) continue;
                try
                {
                    if (batched)
                        rig.Begin(stage, deltaTime, unscaledDeltaTime);
                    else
                        rig.Run(stage, deltaTime, unscaledDeltaTime);
                }
                catch (Exception exception)
                {
                    Debug.LogException(exception, rig);
                }
            }
            if (batched)
                Finish();
            _running = false;
            if (!_hasGaps) return;
            _hasGaps = false;
            int kept = 0;
            for (int i = 0; i < _rigs.Count; i++)
            {
                LegRig rig = _rigs[i];
                if (rig is null) continue;
                rig.LoopIndex = kept;
                _rigs[kept++] = rig;
            }
            _rigs.RemoveRange(kept, _rigs.Count - kept);
            if (kept == 0)
                LegProbes.Dispose();
        }

        private static void Finish()
        {
            LegProbes.Execute();
            for (int i = 0; i < _rigs.Count; i++)
            {
                LegRig rig = _rigs[i];
                if (rig is null) continue;
                try
                {
                    rig.Finish();
                }
                catch (Exception exception)
                {
                    Debug.LogException(exception, rig);
                }
            }
            LegProbes.End();
        }
    }
}
