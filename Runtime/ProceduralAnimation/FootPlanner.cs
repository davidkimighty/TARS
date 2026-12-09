using UnityEngine;

namespace TARS.ProceduralAnimation
{
    internal sealed class FootPlanner
    {
        private const float KickShapePeak = 0.544f;
        private const float KickMinStep = 1e-3f;
        private const float MinClearanceArc = 0.1f;
        private const float MinClearanceFacing = 0.5f;
        private const int PullInPasses = 3;
        private const float MinPullSqr = 1e-6f;

        private readonly GroundProbe _probe;
        private readonly MotionTracker _motion;
        private readonly GaitClock _clock;
        private BodyFrame _frame;
        private GaitSettings _gait;
        private StepStyle _style;
        private float _probeHeight;
        private float _probeRadius;
        private float _footholdSearch;
        private bool _limitReach;

        public FootPlanner(GroundProbe probe, MotionTracker motion, GaitClock clock)
        {
            _probe = probe;
            _motion = motion;
            _clock = clock;
        }

        public void Begin(in BodyFrame frame, GaitSettings gait, StepStyle style, float probeHeight, float probeRadius, float footholdSearch, bool limitReach)
        {
            _frame = frame;
            _gait = gait;
            _style = style;
            _probeHeight = probeHeight;
            _probeRadius = probeRadius;
            _footholdSearch = footholdSearch;
            _limitReach = limitReach;
        }

        public void UpdateTarget(Leg leg, ref LegState state, float touchdownTime, float landingTime, float deltaTime)
        {
            Vector3 up = _frame.Up;
            Vector3 home = Home(state.Placement, state.RestFootLocal, touchdownTime, landingTime, deltaTime, ref state.PlacementVelocity, out Vector3 position, out Vector3 body, out Quaternion bodyRotation);
            state.Placement = home;
            state.ProbeOrigin = home + up * (_probeHeight * state.HipHeight);
            FootholdQuery query = Query(leg, state, home, body, bodyRotation);
            Vector3 forward = query.Forward;
            state.TargetOnGround = _probe.Place(query, ref state.FootholdOffset, out Vector3 point, out Vector3 normal, out Collider surface);
            Vector3 hip = position + up * (Vector3.Dot(_motion.Velocity, up) * touchdownTime) + bodyRotation * state.RestUpperLocal;
            if (state.TargetOnGround && _limitReach)
                PullIn(leg, state, hip, ref point, ref normal, ref surface);
            float reach = state.MaxReach * _gait.Overreach;
            state.TargetSurface = surface;
            state.TargetPosition = state.TargetOnGround ? point + normal * leg.TipHeight : home;
            state.TargetInReach = state.TargetOnGround && (!_limitReach || (state.TargetPosition - hip).sqrMagnitude <= reach * reach);
            state.TargetRotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(forward, normal), normal);
        }

        public void Prefetch(Leg leg, in LegState state, float touchdownTime, float landingTime, float deltaTime)
        {
            Vector3 placementVelocity = state.PlacementVelocity;
            Vector3 home = Home(state.Placement, state.RestFootLocal, touchdownTime, landingTime, deltaTime, ref placementVelocity, out _, out Vector3 body, out Quaternion bodyRotation);
            _probe.Prefetch(Query(leg, state, home, body, bodyRotation));
        }

        public void BeginSwing(Leg leg, ref LegState state)
        {
            state.ClearanceTarget = state.TargetPosition;
            state.ClearanceGoal = 0f;
            state.ClearanceGoal = MeasureClearance(leg, state, 0f);
            state.SwingClearance = state.ClearanceGoal;
        }

        public float SwingLift(Leg leg, ref LegState state, float t, float deltaTime, out Vector3 lift)
        {
            float travel = SwingTravel(t, _style.LiftOffSpeed);
            float settleDistance = _gait.SettleDistance * state.HipHeight;
            if ((state.TargetPosition - state.ClearanceTarget).sqrMagnitude > settleDistance * settleDistance)
            {
                state.ClearanceTarget = state.TargetPosition;
                state.ClearanceGoal = Mathf.Max(state.ClearanceGoal, MeasureClearance(leg, state, travel));
            }
            state.SwingClearance = Mathf.MoveTowards(state.SwingClearance, state.ClearanceGoal, state.HipHeight * deltaTime / Mathf.Max(state.SwingDuration, deltaTime));
            Vector3 up = _frame.Up;
            Vector3 step = Vector3.ProjectOnPlane(state.TargetPosition - state.LiftOffPosition, up);
            float stepDistance = step.magnitude;
            float stepScale = Mathf.Clamp01(stepDistance / (_style.FullLiftStep * state.HipHeight));
            float stepHeight = _style.Height(_clock.SpeedBlend) * state.HipHeight;
            lift = up * ((stepHeight * stepScale + state.SwingClearance) * _style.Arc.Evaluate(travel));
            if (stepDistance > KickMinStep)
                lift += (up - step / stepDistance) * (_style.Kick(_clock.SpeedBlend) * state.HipHeight * stepScale * KickShape(t));
            return travel;
        }

        private Vector3 Home(Vector3 placement, Vector3 restFootLocal, float touchdownTime, float landingTime, float deltaTime, ref Vector3 placementVelocity, out Vector3 position, out Vector3 body, out Quaternion bodyRotation)
        {
            _motion.Predict(_frame.Position, _frame.Up, touchdownTime, out position, out Vector3 velocity);
            Quaternion predictedTurn = Quaternion.AngleAxis(_motion.AngularVelocity.magnitude * (touchdownTime + landingTime) * Mathf.Rad2Deg, _motion.AngularVelocity);
            body = position + velocity * landingTime;
            bodyRotation = predictedTurn * _frame.Rotation;
            Vector3 home = body + bodyRotation * restFootLocal;
            if (deltaTime > 0f)
                return Vector3.SmoothDamp(placement, home, ref placementVelocity, _gait.SwingSmoothing * _clock.PendulumTime, Mathf.Infinity, deltaTime);
            placementVelocity = Vector3.zero;
            return home;
        }

        private FootholdQuery Query(Leg leg, in LegState state, Vector3 home, Vector3 body, Quaternion bodyRotation)
        {
            FootholdQuery query;
            query.Home = home;
            query.Rest = _frame.ToWorldPoint(state.RestFootLocal);
            query.Up = _frame.Up;
            query.Forward = bodyRotation * state.RestForwardLocal;
            query.FootLength = leg.HasFoot && leg.Foot.Oriented ? leg.Foot.Length : 0f;
            query.Lift = leg.TipHeight;
            query.Hip = body + bodyRotation * state.RestUpperLocal;
            query.Reach = state.MaxReach * _gait.Overreach;
            query.Search = _footholdSearch * state.HipHeight;
            query.Scale = state.HipHeight;
            return query;
        }

        private void PullIn(Leg leg, in LegState state, Vector3 hip, ref Vector3 point, ref Vector3 normal, ref Collider surface)
        {
            Vector3 up = _frame.Up;
            float reach = state.MaxReach * _gait.PlantReach;
            for (int i = 0; i < PullInPasses; i++)
            {
                Vector3 offset = point + normal * leg.TipHeight - hip;
                float drop = Vector3.Dot(offset, up);
                Vector3 planar = offset - up * drop;
                float planarSqr = planar.sqrMagnitude;
                float allowedSqr = reach * reach - drop * drop;
                if (planarSqr <= allowedSqr || planarSqr <= MinPullSqr) return;
                Vector3 pulled = hip + up * drop + planar * Mathf.Sqrt(Mathf.Max(allowedSqr, 0f) / planarSqr);
                if (!_probe.Probe(pulled, up, state.HipHeight, out Vector3 candidatePoint, out Vector3 candidateNormal, out Collider candidateSurface, out bool valid) || !valid) return;
                point = candidatePoint;
                normal = candidateNormal;
                surface = candidateSurface;
            }
        }

        private float MeasureClearance(Leg leg, in LegState state, float fromTravel)
        {
            Vector3 up = _frame.Up;
            if (Vector3.Dot(state.TargetRotation * Vector3.up, up) < MinClearanceFacing)
                return 0f;
            Vector3 step = Vector3.ProjectOnPlane(state.TargetPosition - state.LiftOffPosition, up);
            float stepDistance = step.magnitude;
            Vector3 ahead = stepDistance > KickMinStep ? step / stepDistance : Vector3.zero;
            float lift = _style.Height(_clock.SpeedBlend) * state.HipHeight * Mathf.Clamp01(stepDistance / (_style.FullLiftStep * state.HipHeight));
            float radius = _probeRadius * state.HipHeight;
            float tolerance = _style.ClearanceTolerance * state.HipHeight;
            float limit = _style.MaxClearance * state.HipHeight;
            float height = lift + state.ClearanceGoal;
            float raise = radius + tolerance - leg.TipHeight;
            float clearance = 0f;
            float travel = fromTravel;
            Vector3 from = SwingPoint(state, travel, height, raise);
            for (int i = 1; i <= _style.ClearanceSegments; i++)
            {
                float nextTravel = Mathf.Lerp(fromTravel, 1f, (float)i / _style.ClearanceSegments);
                Vector3 to = SwingPoint(state, nextTravel, height, raise);
                Vector3 segment = to - from;
                float length = segment.magnitude;
                if (length > KickMinStep && _probe.Sweep(from, segment / length, radius, length, out GroundHit hit))
                {
                    float hitTravel = Mathf.Lerp(travel, nextTravel, hit.Distance / length);
                    float top = Vector3.Dot(hit.Point, up);
                    if (_probe.Probe(hit.Point + ahead * radius, up, state.HipHeight, out Vector3 point, out _, out _, out _))
                        top = Mathf.Max(top, Vector3.Dot(point, up));
                    float protrusion = top - Vector3.Dot(Vector3.LerpUnclamped(state.LiftOffPosition, state.TargetPosition, hitTravel), up) + leg.TipHeight;
                    if (protrusion > tolerance)
                        clearance = Mathf.Max(clearance, Mathf.Min((protrusion + tolerance) / Mathf.Max(_style.Arc.Evaluate(hitTravel), MinClearanceArc) - lift, limit));
                }
                from = to;
                travel = nextTravel;
            }
            return clearance;
        }

        private Vector3 SwingPoint(in LegState state, float travel, float height, float raise)
        {
            return Vector3.LerpUnclamped(state.LiftOffPosition, state.TargetPosition, travel) + _frame.Up * (height * _style.Arc.Evaluate(travel) + raise);
        }

        private static float KickShape(float t)
        {
            float rise = Mathf.Sin(Mathf.PI * t);
            return rise * rise * (1f - t) / KickShapePeak;
        }

        private static float SwingTravel(float t, float liftOffSpeed)
        {
            return t * (liftOffSpeed + t * (3f - 2f * liftOffSpeed + t * (liftOffSpeed - 2f)));
        }
    }
}
