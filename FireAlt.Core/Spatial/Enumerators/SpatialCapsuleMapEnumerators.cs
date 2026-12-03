using System.Runtime.CompilerServices;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace FireAlt.Core
{
    public struct SpatialCapsuleHit
    {
        /// <summary> Index into the arrays the map was built from. </summary>
        public int Index;
        public float3 Center;
        public float Radius;

        /// <summary> How far the capsule reaches up and down the world Y axis from its center. 0 for a capsule. </summary>
        public float HalfHeight;

        /// <summary> Point of the shape's vertical segment nearest to <paramref name="point" />. </summary>
        public float3 ClosestOnAxis(float3 point) => SpatialCapsule.ClosestOnAxis(Center, HalfHeight, point);
    }

    public struct SpatialCapsuleEntity
    {
        public Entity Entity;
        public int Index;
        public float3 Center;
        public float Radius;
        public float HalfHeight;

        public void Deconstruct(out Entity entity, out float3 center)
        {
            entity = Entity;
            center = Center;
        }
    }

    public struct SpatialCapsuleCastHit
    {
        public int Index;
        public float Distance;
        public float3 Position;
        public float3 Normal;
    }

    /// <summary> Lets a cast skip capsules, for example the caster itself. </summary>
    public interface ISpatialCapsuleFilter
    {
        bool Accept(int index);
    }

    public interface ISpatialCapsuleEnumerator
    {
        SpatialCapsuleHit Current { get; }

        bool MoveNext();
    }

    public static class SpatialCapsuleMapEnumerators
    {
        public static AabbEnumerator CapsulesInAabb(this in SpatialCapsuleMap.ReadOnly map, AABB aabb)
        {
            return new AabbEnumerator(map, aabb.Min, aabb.Max);
        }

        public static SphereEnumerator CapsulesInSphere(this in SpatialCapsuleMap.ReadOnly map, float3 center,
            float radius)
        {
            return new SphereEnumerator(new AabbEnumerator(map, center - radius, center + radius), center, radius);
        }

        public static BoxEnumerator CapsulesInBox(this in SpatialCapsuleMap.ReadOnly map, float3 center,
            quaternion rotation, float3 halfExtents)
        {
            var axes = new float3x3(rotation);
            var extents = math.abs(axes.c0) * halfExtents.x + math.abs(axes.c1) * halfExtents.y
                + math.abs(axes.c2) * halfExtents.z;
            return new BoxEnumerator(new AabbEnumerator(map, center - extents, center + extents), center,
                math.inverse(rotation), halfExtents);
        }

        public static EntityEnumerator<AabbEnumerator> EntitiesInAabb(this in EntitySpatialCapsuleMap.ReadOnly map,
            AABB aabb)
        {
            return new EntityEnumerator<AabbEnumerator>(map.Entities.AsReadOnly(), map.Spatial.CapsulesInAabb(aabb));
        }

        public static EntityEnumerator<SphereEnumerator> EntitiesInSphere(
            this in EntitySpatialCapsuleMap.ReadOnly map, float3 center, float radius)
        {
            return new EntityEnumerator<SphereEnumerator>(map.Entities.AsReadOnly(),
                map.Spatial.CapsulesInSphere(center, radius));
        }

        public static EntityEnumerator<BoxEnumerator> EntitiesInBox(this in EntitySpatialCapsuleMap.ReadOnly map,
            float3 center, quaternion rotation, float3 halfExtents)
        {
            return new EntityEnumerator<BoxEnumerator>(map.Entities.AsReadOnly(),
                map.Spatial.CapsulesInBox(center, rotation, halfExtents));
        }

        /// <summary> Closest capsule hit by a capsule swept along a normalized direction. </summary>
        public static bool SphereCast(this in SpatialCapsuleMap.ReadOnly map, float3 origin, float radius,
            float3 direction, float maxDistance, out SpatialCapsuleCastHit hit)
        {
            var filter = new IgnoreIndexFilter { Index = -1 };
            return map.SphereCast(origin, radius, direction, maxDistance, ref filter, out hit);
        }

        public static bool SphereCast(this in SpatialCapsuleMap.ReadOnly map, float3 origin, float radius,
            float3 direction, float maxDistance, int ignoreIndex, out SpatialCapsuleCastHit hit)
        {
            var filter = new IgnoreIndexFilter { Index = ignoreIndex };
            return map.SphereCast(origin, radius, direction, maxDistance, ref filter, out hit);
        }

        public static bool SphereCast(this in EntitySpatialCapsuleMap.ReadOnly map, float3 origin, float radius,
            float3 direction, float maxDistance, Entity ignore, out SpatialCapsuleCastHit hit)
        {
            var filter = new IgnoreEntityFilter { Entities = map.Entities.AsReadOnly(), Entity = ignore };
            return map.Spatial.SphereCast(origin, radius, direction, maxDistance, ref filter, out hit);
        }

        public static bool SphereCast<T>(this in SpatialCapsuleMap.ReadOnly map, float3 origin, float radius,
            float3 direction, float maxDistance, ref T filter, out SpatialCapsuleCastHit hit)
            where T : struct, ISpatialCapsuleFilter
        {
            var end = origin + direction * maxDistance;
            var best = float.MaxValue;
            SpatialCapsuleHit bestCapsule = default;
            foreach (var capsule in new AabbEnumerator(map, math.min(origin, end) - radius,
                         math.max(origin, end) + radius))
            {
                var distance = SpatialCapsule.CastDistance(origin - capsule.Center, radius + capsule.Radius,
                    capsule.HalfHeight, direction);
                if (distance > maxDistance)
                {
                    continue;
                }

                // Ties go to the lower index so the result does not depend on how the map was laid out.
                if ((distance < best || (distance == best && capsule.Index < bestCapsule.Index))
                    && filter.Accept(capsule.Index))
                {
                    best = distance;
                    bestCapsule = capsule;
                }
            }

            if (best == float.MaxValue)
            {
                hit = default;
                return false;
            }

            var center = origin + direction * best;
            var axisPoint = bestCapsule.ClosestOnAxis(center);
            var normal = math.normalizesafe(center - axisPoint, -direction);
            hit = new SpatialCapsuleCastHit
            {
                Index = bestCapsule.Index,
                Distance = best,
                Normal = normal,
                Position = axisPoint + normal * bestCapsule.Radius,
            };
            return true;
        }

        private struct IgnoreIndexFilter : ISpatialCapsuleFilter
        {
            public int Index;

            public bool Accept(int index) => index != Index;
        }

        private struct IgnoreEntityFilter : ISpatialCapsuleFilter
        {
            public NativeArray<Entity>.ReadOnly Entities;
            public Entity Entity;

            public bool Accept(int index) => Entities[index] != Entity;
        }

        /// <summary> Capsules overlapping an axis-aligned box. </summary>
        public struct AabbEnumerator : ISpatialCapsuleEnumerator
        {
            private NativeArray<int>.ReadOnly _starts;
            private NativeArray<uint>.ReadOnly _keys;
            private NativeArray<SpatialCapsuleMapSlot>.ReadOnly _slots;
            private NativeArray<int>.ReadOnly _indices;
            private NativeArray<SpatialCapsuleMapLevel>.ReadOnly _levels;
            private readonly SpatialCapsuleMapHeader _header;
            private readonly float3 _min;
            private readonly float3 _max;

            private SpatialCapsuleHit _current;
            private int _level;
            private int _x;
            private int _y;
            private int _x0;
            private int _x1;
            private int _y1;
            private int _slot;
            private int _slotEnd;
            private uint _key;
            private bool _loose;

            internal AabbEnumerator(in SpatialCapsuleMap.ReadOnly map, float3 min, float3 max)
            {
                _starts = map.Starts.AsReadOnly();
                _keys = map.Keys.AsReadOnly();
                _slots = map.Slots.AsReadOnly();
                _indices = map.Indices.AsReadOnly();
                _levels = map.Levels.AsReadOnly();
                _header = map.Header.Value;
                _min = min;
                _max = max;
                _current = default;
                _level = -1;
                _x = 0;
                _y = 0;
                _x0 = 0;
                _x1 = 0;
                _y1 = 0;
                _slot = 0;
                _slotEnd = 0;
                _key = 0;
                _loose = false;
            }

            public SpatialCapsuleHit Current => _current;

            public AabbEnumerator GetEnumerator() => this;

            public bool MoveNext()
            {
                while (true)
                {
                    while (_slot < _slotEnd)
                    {
                        var slot = _slot++;
                        if (!_loose && _keys[slot] != _key)
                        {
                            continue;
                        }

                        var shape = _slots[slot];
                        var outside = math.max(math.max(_min - shape.Center, shape.Center - _max), 0f);
                        outside.y = math.max(outside.y - shape.HalfHeight, 0f);
                        if (math.lengthsq(outside) > shape.Radius * shape.Radius)
                        {
                            continue;
                        }

                        _current = new SpatialCapsuleHit
                        {
                            Index = _indices[slot],
                            Center = shape.Center,
                            Radius = shape.Radius,
                            HalfHeight = shape.HalfHeight,
                        };
                        return true;
                    }

                    if (!NextRange())
                    {
                        return false;
                    }
                }
            }

            private bool NextRange()
            {
                if (_loose)
                {
                    return false;
                }

                if (_level >= 0)
                {
                    if (++_x <= _x1)
                    {
                        SetCell();
                        return true;
                    }

                    if (++_y <= _y1)
                    {
                        _x = _x0;
                        SetCell();
                        return true;
                    }
                }

                while (++_level < _levels.Length)
                {
                    var level = _levels[_level];
                    var maxCell = (float2)level.MaxCell;
                    var low = (_min.xz - level.MaxRadius - _header.Origin) * level.InvCellSize;
                    var high = (_max.xz + level.MaxRadius - _header.Origin) * level.InvCellSize;
                    if (math.any(high < 0f) || math.any(low >= maxCell + 1f))
                    {
                        continue;
                    }

                    var first = (int2)math.floor(math.clamp(low, 0f, maxCell));
                    var last = (int2)math.floor(math.clamp(high, 0f, maxCell));
                    _x0 = first.x;
                    _x1 = last.x;
                    _y1 = last.y;
                    _x = first.x;
                    _y = first.y;
                    SetCell();
                    return true;
                }

                _loose = true;
                _slot = _header.GridCount;
                _slotEnd = _header.Count;
                return _slot < _slotEnd;
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private void SetCell()
            {
                var cell = new int2(_x, _y);
                var bucket = SpatialCapsuleMap.Bucket(_level, cell, _header.BucketMask);
                _key = SpatialCapsuleMap.Key(_level, cell);
                _slot = _starts[bucket];
                _slotEnd = _starts[bucket + 1];
            }
        }

        /// <summary> Capsules overlapping a capsule. </summary>
        public struct SphereEnumerator : ISpatialCapsuleEnumerator
        {
            private AabbEnumerator _capsules;
            private readonly float3 _center;
            private readonly float _radius;

            internal SphereEnumerator(AabbEnumerator capsules, float3 center, float radius)
            {
                _capsules = capsules;
                _center = center;
                _radius = radius;
            }

            public SpatialCapsuleHit Current => _capsules.Current;

            public SphereEnumerator GetEnumerator() => this;

            public bool MoveNext()
            {
                while (_capsules.MoveNext())
                {
                    var capsule = _capsules.Current;
                    var reach = _radius + capsule.Radius;
                    if (math.distancesq(capsule.ClosestOnAxis(_center), _center) <= reach * reach)
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        /// <summary> Capsules overlapping an oriented box. </summary>
        public struct BoxEnumerator : ISpatialCapsuleEnumerator
        {
            private const float UprightTolerance = 1e-5f;

            private AabbEnumerator _capsules;
            private readonly float3 _center;
            private readonly quaternion _inverseRotation;
            private readonly float3 _halfExtents;
            private readonly float3 _localUp;
            private readonly bool _upright;

            internal BoxEnumerator(AabbEnumerator capsules, float3 center, quaternion inverseRotation,
                float3 halfExtents)
            {
                _capsules = capsules;
                _center = center;
                _inverseRotation = inverseRotation;
                _halfExtents = halfExtents;
                _localUp = math.rotate(inverseRotation, math.up());
                _upright = math.all(math.abs(_localUp - math.up()) < UprightTolerance);
            }

            public SpatialCapsuleHit Current => _capsules.Current;

            public BoxEnumerator GetEnumerator() => this;

            public bool MoveNext()
            {
                while (_capsules.MoveNext())
                {
                    var capsule = _capsules.Current;
                    var local = math.rotate(_inverseRotation, capsule.Center - _center);
                    if (_upright)
                    {
                        // A vertical segment against a box that is only turned about Y just makes the box taller.
                        var extents = _halfExtents;
                        extents.y += capsule.HalfHeight;
                        if (math.lengthsq(math.max(math.abs(local) - extents, 0f)) <= capsule.Radius * capsule.Radius)
                        {
                            return true;
                        }

                        continue;
                    }

                    var reach = _halfExtents + capsule.HalfHeight * math.abs(_localUp) + capsule.Radius;
                    if (math.any(math.abs(local) > reach))
                    {
                        continue;
                    }

                    var distanceSq = SpatialCapsule.BoxDistanceSq(local, _localUp, capsule.HalfHeight, _halfExtents);
                    if (distanceSq <= capsule.Radius * capsule.Radius)
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        public struct EntityEnumerator<T>
            where T : struct, ISpatialCapsuleEnumerator
        {
            private NativeArray<Entity>.ReadOnly _entities;
            private T _capsules;

            internal EntityEnumerator(NativeArray<Entity>.ReadOnly entities, T capsules)
            {
                _entities = entities;
                _capsules = capsules;
            }

            public SpatialCapsuleEntity Current
            {
                get
                {
                    var capsule = _capsules.Current;
                    return new SpatialCapsuleEntity
                    {
                        Entity = _entities[capsule.Index],
                        Index = capsule.Index,
                        Center = capsule.Center,
                        Radius = capsule.Radius,
                        HalfHeight = capsule.HalfHeight,
                    };
                }
            }

            public EntityEnumerator<T> GetEnumerator() => this;

            public bool MoveNext() => _capsules.MoveNext();
        }
    }
}
