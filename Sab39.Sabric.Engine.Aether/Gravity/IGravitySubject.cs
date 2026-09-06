using System;
using System.Collections.Generic;
using System.Text;

namespace Sab39.Sabric.Engine.Aether.Gravity;

public interface IGravitySubject : IGameObject
{
    bool IsGravitySubject => true;
}
