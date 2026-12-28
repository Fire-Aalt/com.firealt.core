using FireAlt.Core.Testing;
using NUnit.Framework;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using UnityEngine;

namespace FireAlt.Core.Tests
{
    public class HybridEntityOwnerTests
    {
        [Test]
        public void Owner_RecreatesEntityAfterWorldIsRecreated()
        {
            var gameObject = new GameObject("Owner", typeof(HybridEntitySyncTestBehaviour));
            var behaviour = gameObject.GetComponent<HybridEntitySyncTestBehaviour>();
            var owner = new HybridEntityOwner();
            World first = null;
            World second = null;
            int builds = 0;
            try
            {
                first = new World("Owner First");
                using (new InjectionWorldScope(first))
                {
                    owner.Ensure(behaviour, Build);
                    Entity firstEntity = owner.Entity;
                    Assert.That(owner.World, Is.EqualTo(first));
                    Assert.That(first.EntityManager.HasComponent<LocalToWorld>(firstEntity), Is.True);
                    Assert.That(first.EntityManager.GetComponentData<HybridEntitySync>(firstEntity).DestroyWithOwner, Is.True);
                }

                first.Dispose();
                Assert.That(owner.Entity, Is.EqualTo(Entity.Null));

                second = new World("Owner Second");
                using (new InjectionWorldScope(second))
                {
                    second.GetOrCreateSystemManaged<HybridEntityOwnerSystem>().Update();

                    Assert.That(owner.World, Is.EqualTo(second));
                    Assert.That(second.EntityManager.Exists(owner.Entity), Is.True);
                    Assert.That(builds, Is.EqualTo(2));

                    Entity entity = owner.Entity;
                    owner.Release();
                    Assert.That(second.EntityManager.Exists(entity), Is.False);
                    Assert.That(owner.IsRegistered, Is.False);
                }
            }
            finally
            {
                owner.Release();
                if (first is { IsCreated: true })
                {
                    first.Dispose();
                }

                if (second is { IsCreated: true })
                {
                    second.Dispose();
                }

                Object.DestroyImmediate(gameObject);
            }

            void Build(ref EntityCommands.EntityManagerCommands commands)
            {
                builds++;
                commands.AddComponent(new LocalToWorld { Value = float4x4.identity });
            }
        }
    }
}
