using System;
using JetBrains.Annotations;
using Robust.Shared.Timing;

namespace Robust.Client.Timing
{
    [NotContentImplementable]
    public interface IClientGameTiming : IGameTiming
    {
        /// <summary>
        /// This is functionally the clients "current-tick" before prediction, and represents the target value for <see
        /// cref="LastRealTick"/>. This value should increment by at least one every tick. It may increase by more than
        /// that if we apply several server states within a single tick.
        /// </summary>
        GameTick LastProcessedTick { get; set; }

        /// <summary>
        /// The last real non-extrapolated server state that was applied. Without networking issues, this tick should
        /// always correspond to <see cref="LastRealTick"/>, however if there is a missing states or the buffer has run
        /// out, this value may be smaller..
        /// </summary>
        GameTick LastRealTick { get; set; }

        /// <summary>
        /// True means frame-based visuals such as sprites should stop.
        /// </summary>
        bool AnimationsPaused { get; set; }

        /// <summary>
        /// Speed of animations relative to visual time ingame i.e. if the game is running at 2x speed this will be 2.0
        /// </summary>
        float AnimationSpeed { get; }

        /// <summary>
        /// How long frame-based visuals have been animating for in real time, scaled by <see cref="AnimationSpeed"/>
        /// each frame. Use this instead of <see cref="IGameTiming.RealTime"/> for things in the game world.
        /// </summary>
        TimeSpan AnimationTime { get; }

        void StartPastPrediction();
        void EndPastPrediction();

        void StartStateApplication();
        void EndStateApplication();

        [MustUseReturnValue]
        PredictionGuard StartPastPredictionArea()
        {
            StartPastPrediction();

            return new PredictionGuard(this);
        }

        [MustUseReturnValue]
        StateApplicationGuard StartStateApplicationArea()
        {
            StartStateApplication();

            return new StateApplicationGuard(this);
        }
    }
}
