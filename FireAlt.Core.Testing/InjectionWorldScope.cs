using System;
using Unity.Entities;

namespace FireAlt.Core.Testing
{
    /// <summary>Makes a world the default injection world until disposed. Dispose the scope before its world.</summary>
    public readonly struct InjectionWorldScope : IDisposable
    {
#if UNITY_7000_0_OR_NEWER
        private readonly World _world;

        public InjectionWorldScope(World world)
        {
            _world = world;
            World.PushWorldStack(world);
        }

        public void Dispose()
        {
            World.PopWorldStack(_world);
        }
#else
        private readonly World _previous;

        public InjectionWorldScope(World world)
        {
            _previous = World.DefaultGameObjectInjectionWorld;
            World.DefaultGameObjectInjectionWorld = world;
        }

        public void Dispose()
        {
            World.DefaultGameObjectInjectionWorld = _previous;
        }
#endif
    }
}
