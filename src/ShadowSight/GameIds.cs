using System;
using Il2CppInterop.Runtime.InteropTypes;

namespace ShadowSight
{
    /// <summary>The C# object around a game object can be replaced on 5.0, so identity is the game object's address.</summary>
    internal static class GameIds
    {
        internal static IntPtr Id(this Il2CppObjectBase o) => o == null ? IntPtr.Zero : o.Pointer;
    }
}
