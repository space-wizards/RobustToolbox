using Robust.Shared.Audio.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Robust.Client.Audio
{
    /// <summary>
    /// Raise during the <see cref="AudioSystem.ProcessStream"/>
    /// </summary>
    /// <param name="comp">Audio source component</param>
    /// <param name="xform">Audio source transform</param>
    /// <param name="listener">listener map coordinates</param>
    public sealed class AudioPlayingEvent(AudioComponent comp, TransformComponent xform, MapCoordinates listener) : EntityEventArgs
    {
        public AudioComponent Comp = comp;
        public TransformComponent Xform = xform;
        public MapCoordinates Listener = listener;
    }
}
