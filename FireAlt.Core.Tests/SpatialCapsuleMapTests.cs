using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using Random = Unity.Mathematics.Random;

namespace FireAlt.Core.Tests
{
    public class SpatialCapsuleMapTests
    {
        private const int QueriesPerCase = 40;

        private NativeList<float3> _positions;
        private NativeList<float> _radii;
        private NativeList<float> _halfHeights;
        private SpatialCapsuleMap _map;

        [SetUp]
        public void SetUp()
        {
            _positions = new NativeList<float3>(Allocator.Persistent);
            _radii = new NativeList<float>(Allocator.Persistent);
            _halfHeights = new NativeList<float>(Allocator.Persistent);
        }

        [TearDown]
        public void TearDown()
        {
            if (_map.IsCreated)
            {
                _map.Dispose();
            }

            _map = default;
            _positions.Dispose();
            _radii.Dispose();
            _halfHeights.Dispose();
        }

        [TestCase(1, 16)]
        [TestCase(2, 0)]
        public void AllCapsules_MatchBruteForce(int seed, int looseThreshold)
        {
            var random = new Random((uint)seed);
            AddCrowd(ref random, 300, 18f, 3f, 0.44f, 0.56f, 0.2f, 1.1f);
            AddCrowd(ref random, 60, 18f, 3f, 1f, 1.2f, 0.4f, 2.4f);
            AddCrowd(ref random, 5, 40f, 3f, 4f, 5f, 2f, 8f);

            var config = SpatialCapsuleMapConfig.Default;
            config.LooseThreshold = looseThreshold;
            AssertMatchesBruteForce(config, (uint)seed);
        }

        [Test]
        public void CapsuleCast_MatchesBruteForce()
        {
            var random = new Random(1);
            AddCrowd(ref random, 400, 17f, 2f, 0.44f, 0.56f);
            AddCrowd(ref random, 100, 17f, 2f, 0.44f, 0.56f, 0.2f, 1.5f);
            AddCrowd(ref random, 8, 30f, 2f, 1.5f, 2f, 3f, 5f);
            Build(SpatialCapsuleMapConfig.Default);
            var map = _map.AsReadOnly();

            var hits = 0;
            var capsuleHits = 0;
            for (var i = 0; i < 400; i++)
            {
                var ignore = random.NextInt(_positions.Length);
                var origin = _positions[ignore] + new float3(0f, random.NextFloat(-2f, 4f), 0f);
                var radius = _radii[ignore] * 0.9f;
                var direction = random.NextFloat3Direction();
                var distance = random.NextFloat(0.1f, 8f);

                var expected = BruteCast(origin, radius, direction, distance, ignore, out var expectedDistance);
                var found = map.SphereCast(origin, radius, direction, distance, ignore, out var hit);

                Assert.That(found, Is.EqualTo(expected >= 0));
                if (!found)
                {
                    continue;
                }

                hits++;
                capsuleHits += _halfHeights[hit.Index] > 0f ? 1 : 0;
                Assert.That(hit.Distance, Is.EqualTo(expectedDistance).Within(1e-4f));
                Assert.That(math.length(hit.Normal), Is.EqualTo(1f).Within(1e-3f));
                var axisPoint = SpatialCapsule.ClosestOnAxis(_positions[hit.Index], _halfHeights[hit.Index],
                    hit.Position);
                Assert.That(math.distance(hit.Position, axisPoint), Is.EqualTo(_radii[hit.Index]).Within(1e-3f));
            }

            Assert.That(hits, Is.GreaterThan(100));
            Assert.That(capsuleHits, Is.GreaterThan(30));
        }

        private void AssertMatchesBruteForce(SpatialCapsuleMapConfig config, uint seed)
        {
            Build(config);
            var map = _map.AsReadOnly();
            Assert.That(map.Count, Is.EqualTo(_positions.Length));

            var boundsMin = new float3(float.MaxValue);
            var boundsMax = new float3(float.MinValue);
            foreach (var position in _positions)
            {
                boundsMin = math.min(boundsMin, position);
                boundsMax = math.max(boundsMax, position);
            }

            var margin = math.cmax(boundsMax - boundsMin) * 0.1f + 1f;
            var random = new Random(seed * 7919u + 1u);
            var total = 0;
            for (var i = 0; i < QueriesPerCase; i++)
            {
                var center = random.NextFloat3(boundsMin - margin, boundsMax + margin);
                var radius = i % 10 == 0 ? random.NextFloat(5f, 20f) : random.NextFloat(0f, 2f);
                var sphere = Collect(map.CapsulesInSphere(center, radius));
                Assert.That(sphere, Is.EquivalentTo(BruteSphere(center, radius)));
                total += sphere.Count;

                var halfSize = random.NextFloat3(0f, i % 10 == 0 ? 15f : 2f);
                var box = Collect(map.CapsulesInAabb(Box(center - halfSize, center + halfSize)));
                Assert.That(box, Is.EquivalentTo(BruteAabb(center - halfSize, center + halfSize)));
                total += box.Count;

                foreach (var rotation in new[]
                         {
                             random.NextQuaternionRotation(), quaternion.RotateY(random.NextFloat(0f, 2f * math.PI)),
                         })
                {
                    var oriented = new List<int>();
                    foreach (var hit in map.CapsulesInBox(center, rotation, halfSize))
                    {
                        oriented.Add(hit.Index);
                    }

                    Assert.That(oriented, Is.EquivalentTo(BruteBox(center, rotation, halfSize)));
                }
            }

            Assert.That(total, Is.GreaterThan(0));
        }

        private static AABB Box(float3 min, float3 max)
        {
            return new AABB { Center = (min + max) * 0.5f, Extents = (max - min) * 0.5f };
        }

        private void Add(float3 position, float radius, float halfHeight = 0f)
        {
            _positions.Add(position);
            _radii.Add(radius);
            _halfHeights.Add(halfHeight);
        }

        private void AddCrowd(ref Random random, int count, float halfSize, float height, float minRadius,
            float maxRadius, float minHalfHeight = 0f, float maxHalfHeight = 0f)
        {
            for (var i = 0; i < count; i++)
            {
                Add(random.NextFloat3(new float3(-halfSize, 0f, -halfSize), new float3(halfSize, height, halfSize)),
                    random.NextFloat(minRadius, maxRadius), random.NextFloat(minHalfHeight, maxHalfHeight));
            }
        }

        private void Build(SpatialCapsuleMapConfig config)
        {
            _map = new SpatialCapsuleMap(config);
            Rebuild();
        }

        private void Rebuild()
        {
            _map.Build(_positions, _radii, _halfHeights, default).Complete();
        }

        private static List<int> Collect(SpatialCapsuleMapEnumerators.AabbEnumerator entries)
        {
            var indices = new List<int>();
            foreach (var entry in entries)
            {
                indices.Add(entry.Index);
            }

            return indices;
        }

        private static List<int> Collect(SpatialCapsuleMapEnumerators.SphereEnumerator entries)
        {
            var indices = new List<int>();
            foreach (var entry in entries)
            {
                indices.Add(entry.Index);
            }

            return indices;
        }

        private List<int> BruteSphere(float3 center, float radius)
        {
            var indices = new List<int>();
            for (var i = 0; i < _positions.Length; i++)
            {
                var reach = radius + _radii[i];
                var nearest = _positions[i];
                nearest.y = math.clamp(center.y, nearest.y - _halfHeights[i], nearest.y + _halfHeights[i]);
                if (math.distancesq(nearest, center) <= reach * reach)
                {
                    indices.Add(i);
                }
            }

            return indices;
        }

        private List<int> BruteAabb(float3 min, float3 max)
        {
            var center = (min + max) * 0.5f;
            var halfExtents = (max - min) * 0.5f;
            var indices = new List<int>();
            for (var i = 0; i < _positions.Length; i++)
            {
                if (_halfHeights[i] > 0f)
                {
                    if (BruteSegmentBoxDistanceSq(_positions[i] - center, math.up(), _halfHeights[i], halfExtents)
                        <= _radii[i] * _radii[i])
                    {
                        indices.Add(i);
                    }

                    continue;
                }

                var outside = math.max(math.max(min - _positions[i], _positions[i] - max), 0f);
                if (math.lengthsq(outside) <= _radii[i] * _radii[i])
                {
                    indices.Add(i);
                }
            }

            return indices;
        }

        private List<int> BruteBox(float3 center, quaternion rotation, float3 halfExtents)
        {
            var indices = new List<int>();
            var inverse = math.inverse(rotation);
            var localUp = math.rotate(inverse, math.up());
            for (var i = 0; i < _positions.Length; i++)
            {
                var local = math.rotate(inverse, _positions[i] - center);
                var distanceSq = _halfHeights[i] > 0f
                    ? BruteSegmentBoxDistanceSq(local, localUp, _halfHeights[i], halfExtents)
                    : math.lengthsq(math.max(math.abs(local) - halfExtents, 0f));
                if (distanceSq <= _radii[i] * _radii[i])
                {
                    indices.Add(i);
                }
            }

            return indices;
        }

        // Ternary search over the segment, independent of the piecewise solution in SpatialCapsule.
        private static double BruteSegmentBoxDistanceSq(float3 center, float3 axis, float halfHeight,
            float3 halfExtents)
        {
            double DistanceSq(double t)
            {
                var point = (double3)center + (double3)axis * t;
                var outside = math.max(math.abs(point) - halfExtents, 0.0);
                return math.lengthsq(outside);
            }

            double low = -halfHeight;
            double high = halfHeight;
            for (var i = 0; i < 200; i++)
            {
                var a = low + (high - low) / 3.0;
                var b = high - (high - low) / 3.0;
                if (DistanceSq(a) <= DistanceSq(b))
                {
                    high = b;
                }
                else
                {
                    low = a;
                }
            }

            return DistanceSq((low + high) * 0.5);
        }

        private int BruteCast(float3 origin, float radius, float3 direction, float maxDistance, int ignore,
            out float bestDistance)
        {
            var best = -1;
            bestDistance = float.MaxValue;
            for (var i = 0; i < _positions.Length; i++)
            {
                if (i == ignore)
                {
                    continue;
                }

                var reach = radius + _radii[i];
                var distance = _halfHeights[i] > 0f
                    ? BruteCapsuleCast(origin, direction, maxDistance, _positions[i], _halfHeights[i], reach)
                    : BruteSphereCast(origin - _positions[i], direction, maxDistance, reach);
                if (distance >= 0f && distance < bestDistance)
                {
                    bestDistance = distance;
                    best = i;
                }
            }

            return best;
        }

        private static float BruteSphereCast(float3 offset, float3 direction, float maxDistance, float reach)
        {
            var c = math.lengthsq(offset) - reach * reach;
            if (c <= 0f)
            {
                return 0f;
            }

            var b = math.dot(offset, direction);
            var discriminant = b * b - c;
            if (b >= 0f || discriminant < 0f)
            {
                return -1f;
            }

            var distance = -b - math.sqrt(discriminant);
            return distance > maxDistance ? -1f : distance;
        }

        // The distance from the swept point to the axis segment is convex along the ray, so a ternary search finds
        // the closest approach and a bisection before it finds the first touch.
        private static float BruteCapsuleCast(float3 origin, float3 direction, float maxDistance, float3 center,
            float halfHeight, float reach)
        {
            double Distance(double t)
            {
                var point = (double3)origin + (double3)direction * t;
                var nearest = (double3)center;
                nearest.y = math.clamp(point.y, center.y - halfHeight, center.y + halfHeight);
                return math.distance(point, nearest);
            }

            if (Distance(0.0) <= reach)
            {
                return 0f;
            }

            double low = 0.0;
            double high = maxDistance;
            for (var i = 0; i < 200; i++)
            {
                var a = low + (high - low) / 3.0;
                var b = high - (high - low) / 3.0;
                if (Distance(a) <= Distance(b))
                {
                    high = b;
                }
                else
                {
                    low = a;
                }
            }

            var closest = (low + high) * 0.5;
            if (Distance(closest) > reach)
            {
                return -1f;
            }

            low = 0.0;
            high = closest;
            for (var i = 0; i < 100; i++)
            {
                var middle = (low + high) * 0.5;
                if (Distance(middle) <= reach)
                {
                    high = middle;
                }
                else
                {
                    low = middle;
                }
            }

            return (float)high;
        }
    }
}
