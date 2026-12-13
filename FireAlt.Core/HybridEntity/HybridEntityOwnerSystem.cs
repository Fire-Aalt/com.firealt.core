using System.Diagnostics.CodeAnalysis;
using Unity.Entities;

namespace FireAlt.Core
{
    [WorldSystemFilter(WorldSystemFilterFlags.Editor | WorldSystemFilterFlags.Default)]
    [UpdateInGroup(typeof(InitializationSystemGroup))]
    public partial class HybridEntityOwnerSystem : SystemBase
    {
        [SuppressMessage("FireAlt.Analyzers", "FA1001", Justification = "Only creates entities that are missing, which happens after a world is recreated or an entity was destroyed.")]
        protected override void OnUpdate() => HybridEntityOwnerRegistry.EnsureAll(World);
    }
}