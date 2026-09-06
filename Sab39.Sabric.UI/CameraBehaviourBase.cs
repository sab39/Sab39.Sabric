namespace Sab39.Sabric.UI;

/// <summary>
/// Something that moves a camera, given a chance once per frame.
/// </summary>
/// <remarks>
/// The push half of the design: a camera is state, and a behaviour is what decides what that state
/// should be this frame. Deadzone follow, lookahead along velocity, smoothing, shake and
/// zoom-to-fit are all this shape.
///
/// Driven from <see cref="FrameTracker.Framed"/> rather than by anything in the engine, and measured
/// in real time rather than simulation time - so a behaviour goes on easing while the game is
/// paused, and does not run hundreds of times a second because the simulation does.
/// </remarks>
public abstract class CameraBehaviourBase
{
    /// <param name="delta">Real milliseconds since the previous frame.</param>
    public abstract void Update(long delta, Camera camera);
}
