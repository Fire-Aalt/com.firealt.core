using Unity.Entities;
using UnityEngine;

namespace FireAlt.Core
{
    public struct HybridEntitySync : IComponentData
    {
        public UnityObjectRef<MonoBehaviour> MonoBehaviour;

        /// <summary>Destroy the entity once its MonoBehaviour is gone, instead of only removing this component.</summary>
        public bool DestroyWithOwner;

        public HybridEntitySync(MonoBehaviour monoBehaviour, bool destroyWithOwner = false)
        {
            MonoBehaviour = monoBehaviour;
            DestroyWithOwner = destroyWithOwner;
        }
    }

    /// <summary>The owner destroys the entity in OnDisable, so nobody has to ask whether the owner is enabled.</summary>
    public struct HybridEntityReleasedOnDisable : IComponentData
    {
    }
}
