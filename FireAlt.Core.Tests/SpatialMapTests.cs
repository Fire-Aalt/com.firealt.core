using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace FireAlt.Core.Tests
{
    public class SpatialMapTests
    {
        [Test]
        public void ScheduleFindNearestNJob_ReturnsClosestEntitiesWithinRadius()
        {
            var map = new EntitySpatialMap(1f);
            var results = new NativeList<EntityWithDistance>(Allocator.Persistent);

            try
            {
                for (var i = 0; i < 50; i++)
                {
                    map.Positions.Add(new SpatialPosition { Position = new float3(i, 0f, 0f) });
                    map.Entities.Add(new Entity { Index = i, Version = 1 });
                }

                map.Spatial.Build(map.Positions, float2.zero, default).Complete();

                var input = new FindNearestNInput(new float3(10.2f, 0f, 0f), 5f, 3, true);
                map.ScheduleFindNearestNJob(ref results, input, default).Complete();

                Assert.That(results.Length, Is.EqualTo(3));
                Assert.That(results[0].Entity.Index, Is.EqualTo(10));
                Assert.That(results[1].Entity.Index, Is.EqualTo(11));
                Assert.That(results[2].Entity.Index, Is.EqualTo(9));

                input = new FindNearestNInput(new float3(10.2f, 0f, 30f), 5f, 3);
                map.ScheduleFindNearestNJob(ref results, input, default).Complete();

                Assert.That(results.Length, Is.EqualTo(0));
            }
            finally
            {
                results.Dispose();
                map.Positions.Dispose();
                map.Entities.Dispose();
                map.Dispose();
            }
        }
    }
}
