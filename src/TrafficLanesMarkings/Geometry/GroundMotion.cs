using System.Collections.Generic;
using Unity.Mathematics;

namespace TrafficLanesMarkings.Geometry
{
    /// <summary>
    /// How a piece of ground moved, worked out from points of which the place before and after is
    /// known: one move and turn for the whole, so a shape carried along keeps its form, plus what
    /// each point moved differently, felt near that point only. A place on one of the points ends
    /// up exactly on it.
    /// </summary>
    public sealed class GroundMotion
    {
        // Keeps the weight of a point finite on the point itself. Square metres.
        private const float kNearestSq = 1e-4f;

        private readonly List<(float3 from, float3 to)> _points = new List<(float3, float3)>(16);
        private float3 _fromCentre;
        private float3 _toCentre;
        private float _sin;
        private float _cos;

        public bool HasPoints => _points.Count > 0;

        public void Clear() => _points.Clear();

        public void Add(float3 from, float3 to) => _points.Add((from, to));

        /// <summary>Call after the last <see cref="Add"/> and before <see cref="Apply"/>.</summary>
        public void Solve()
        {
            _fromCentre = _toCentre = float3.zero;
            for (int i = 0; i < _points.Count; i++)
            {
                _fromCentre += _points[i].from;
                _toCentre += _points[i].to;
            }
            _fromCentre /= math.max(1, _points.Count);
            _toCentre /= math.max(1, _points.Count);

            // The turn that fits all points best, seen from above.
            float along = 0f, across = 0f;
            for (int i = 0; i < _points.Count; i++)
            {
                float2 from = (_points[i].from - _fromCentre).xz;
                float2 to = (_points[i].to - _toCentre).xz;
                along += math.dot(from, to);
                across += from.x * to.y - from.y * to.x;
            }
            float length = math.sqrt(along * along + across * across);
            _cos = length > 1e-6f ? along / length : 1f;
            _sin = length > 1e-6f ? across / length : 0f;
        }

        public float3 Apply(float3 place)
        {
            float3 rest = float3.zero;
            float weights = 0f;
            for (int i = 0; i < _points.Count; i++)
            {
                float weight = 1f / (PolygonUtils.DistSqXZ(place, _points[i].from) + kNearestSq);
                rest += (_points[i].to - MoveAndTurn(_points[i].from)) * weight;
                weights += weight;
            }
            return MoveAndTurn(place) + (weights > 0f ? rest / weights : float3.zero);
        }

        private float3 MoveAndTurn(float3 place)
        {
            float3 p = place - _fromCentre;
            return _toCentre + new float3(p.x * _cos - p.z * _sin, p.y, p.x * _sin + p.z * _cos);
        }
    }
}
