// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Engine.Navigation
{
    using System.Collections.Generic;
    using Pal3.Core.Contract.Enums;

    using Vector3 = UnityEngine.Vector3;

    public enum EndOfPathActionType
    {
        Idle = 0,
        DisposeSelf,
        WaitAndReverse
    }

    public sealed class Path
    {
        public MovementMode MovementMode
        {
            get; private set;
        }

        public EndOfPathActionType EndOfPathAction
        {
            get; private set;
        }

        public bool IgnoreObstacle
        {
            get; private set;
        }

        private readonly List<Vector3> _wayPoints = new();

        private int _currentWayPointIndex;

        public void SetPath(IEnumerable<Vector3> wayPoints,
            MovementMode movementMode,
            EndOfPathActionType endOfPathAction,
            bool ignoreObstacle)
        {
            Clear();

            _wayPoints.AddRange(wayPoints);
            _currentWayPointIndex = 0;

            MovementMode = movementMode;
            EndOfPathAction = endOfPathAction;
            IgnoreObstacle = ignoreObstacle;
        }

        // Saves contain a pose, not a waypoint index. Only resume a segment
        // when both the position and heading agree with the authored route.
        public void ResumePatrol(Vector3 position, Vector3 forward, float tolerance)
        {
            if (EndOfPathAction != EndOfPathActionType.WaitAndReverse)
                return;

            int target = -1;
            bool reverse = false;
            float nearest = tolerance * tolerance;
            for (int i = 1; i < _wayPoints.Count; i++)
            {
                Vector3 segment = _wayPoints[i] - _wayPoints[i - 1];
                segment.y = 0f;
                float length = segment.magnitude;
                if (length <= tolerance)
                    continue;

                Vector3 direction = segment / length;
                float alignment = Vector3.Dot(forward, direction);
                if (System.MathF.Abs(alignment) < 0.99f)
                    continue;

                Vector3 offset = position - _wayPoints[i - 1];
                offset.y = 0f;
                float along = UnityEngine.Mathf.Clamp(Vector3.Dot(offset, direction), 0f, length);
                float distance = (offset - direction * along).sqrMagnitude;
                if (distance >= nearest)
                    continue;

                nearest = distance;
                reverse = alignment < 0f;
                target = reverse ? i - 1 : i;
            }

            if (target < 0)
                return;

            // Keep the full route so the next turnaround can retrace it.
            if (reverse)
            {
                _wayPoints.Reverse();
                target = _wayPoints.Count - 1 - target;
            }
            _currentWayPointIndex = target;
        }

        public bool TryStartRunning()
        {
            if (MovementMode != MovementMode.Walk || IsEndOfPath())
                return false;
            MovementMode = MovementMode.Run;
            return true;
        }

        public void Clear()
        {
            MovementMode = 0;
            EndOfPathAction = EndOfPathActionType.Idle;
            _wayPoints.Clear();
            _currentWayPointIndex = 0;
        }

        public bool HasNextWayPoint()
        {
            return _currentWayPointIndex + 1 < _wayPoints.Count;
        }

        public bool MoveToNextWayPoint()
        {
            return ++_currentWayPointIndex < _wayPoints.Count;
        }

        public bool IsEndOfPath()
        {
            return !(_wayPoints.Count > 0 && _currentWayPointIndex < _wayPoints.Count);
        }

        public Vector3[] GetAllWayPoints()
        {
            return _wayPoints.ToArray();
        }

        public Vector3 GetCurrentWayPoint()
        {
            return _wayPoints[_currentWayPointIndex];
        }
    }
}
