using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;

namespace Sab39.Sabric.Engine.Aether.Gravity;

public interface IGravitySource : IGameObject
{
    bool IsGravitySource => true;
    float GravitationalMass { get; }
}
