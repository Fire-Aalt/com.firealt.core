using System.Diagnostics.CodeAnalysis;
using Unity.Entities;

namespace FireAlt.Core
{
    [WorldSystemFilter(WorldSystemFilterFlags.Editor | WorldSystemFilterFlags.Default)]
    [UpdateInGroup(typeof(InitializationSystemGroup))]
    public partial class HybridEntityOwnerSystem : SystemBase
    {
        private int _registryVersion = -1;
        private int _entityVersion;

        [SuppressMessage("FireAlt.Analyzers", "FA1001", Justification = "Only creates entities that are missing, which happens after a world is recreated or an entity was destroyed.")]
        protected override void OnUpdate()
        {
            // An entity can only go missing when an owner or an entity with this component changed.
            int entityVersion = EntityManager.GetComponentOrderVersion<HybridEntitySync>();
            if (World != World.DefaultGameObjectInjectionWorld
                || (_registryVersion == HybridEntityOwnerRegistry.Version && _entityVersion == entityVersion))
            {
                return;
            }

            HybridEntityOwnerRegistry.EnsureAll(World);
            _registryVersion = HybridEntityOwnerRegistry.Version;
            _entityVersion = EntityManager.GetComponentOrderVersion<HybridEntitySync>();
        }
    }
}
