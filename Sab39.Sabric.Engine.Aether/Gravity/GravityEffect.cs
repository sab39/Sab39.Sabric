using System.Numerics;

using Sab39.Sabric.Core;

namespace Sab39.Sabric.Engine.Aether.Gravity;

/// <summary>
/// Gravitational attraction between the objects in the space that claim to take part, falling off
/// with the square of the distance between them.
/// </summary>
/// <remarks>
/// Ours rather than Aether's GravityController, because that one does not do what its own
/// GravityType names say. Measured, by driving a space headlessly and reading back the velocity one
/// tick gives a body at rest:
///
/// - GravityType.DistanceSquared accelerates a body at Strength*M/r. Inverse-linear, not
///   inverse-square: a*r held constant to four decimal places across a sixteenfold sweep of distance.
/// - GravityType.Linear accelerates it at Strength*M, the same at every distance.
///
/// Each law comes out one power of r weaker than its name, which is what multiplying by an
/// unnormalised direction vector would do. No choice of Strength absorbs the difference, and a 1/r
/// force is not a weaker gravity but a different universe: its potential is logarithmic, so nothing
/// can ever reach escape velocity and every orbit is bound.
///
/// Objects claim their own part rather than registering with this or being swept up wholesale, so a
/// space can hold things mass has no opinion about - a goal, a boundary, a marker - and an object
/// that pulls without being pulled costs the loop nothing on the side it sits out of.
/// </remarks>
public sealed class GravityEffect(float strength) : GameEffectBase
{
    /// <summary>
    /// The gravitational constant: two masses a distance apart pull on each other with a force of
    /// Strength*M*m/r^2.
    /// </summary>
    public float Strength { get; } = strength;

    public IEnumerable<IGravitySource> Sources
        => Space.GameObjects.OfType<IGravitySource>().Where(o => o.IsGravitySource);

    public IEnumerable<IGravitySubject> Subjects
        => Space.GameObjects.OfType<IGravitySubject>().Where(o => o.IsGravitySubject);

    /// <remarks>
    /// Every subject against every source, which is not Newton's third law and does not need to be:
    /// a source that is also a subject appears on both sides and gets its own end of the pair that
    /// way, and one that is only a source is a body being declared immovable by whatever built it.
    ///
    /// The sources are pulled out once rather than left as the query, because the inner loop walks
    /// them once per subject and a query re-runs from the top every time it is enumerated.
    ///
    /// Accelerations rather than forces, and one push per subject rather than one per pair, so what
    /// reaches the engine is a single number a body's own mass never comes into.
    /// </remarks>
    public override void Update(long delta, IEffectContext context)
    {
        var sources = Sources.ToList();

        foreach (var subject in Subjects)
        {
            var acceleration = Vector2.Zero;

            foreach (var source in sources)
            {
                if (ReferenceEquals(source, subject)) continue;

                var offset = source.Position - subject.Position;
                var distanceSquared = offset.LengthSquared();

                // Coincident objects are skipped rather than clamped: the pull is undefined there,
                // and clamping would invent a direction to point it in.
                if (distanceSquared < Epsilon) continue;

                acceleration += source.GravitationalMass * offset.Normalized() / distanceSquared;
            }

            context.ApplyAcceleration((GameObjectBase)subject, Strength * acceleration);
        }
    }

    private const float Epsilon = 1e-6f;
}
