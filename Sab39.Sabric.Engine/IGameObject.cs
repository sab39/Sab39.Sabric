using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;

namespace Sab39.Sabric.Engine;

public interface IGameObject
{
    Guid GameObjectId { get; }
    Vector2 Position { get; }
}
