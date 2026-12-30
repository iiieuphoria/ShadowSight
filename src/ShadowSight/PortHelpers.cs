// Helpers for the IL2CPP game of SPT 5.0, shared by the author's mods.
using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using SPTushonka.Reflection.Il2Cpp;
using UnityEngine;

namespace SptPort
{
    internal static class PortHelpers
    {
        /// <summary>new GameObject(name, typeof(A), typeof(B)) took .NET types on Mono.</summary>
        public static GameObject NewObject(string name, params Type[] components)
        {
            var gameObject = new GameObject(name);
            foreach (var component in components)
            {
                gameObject.AddComponent(component.ToIl2Cpp());
            }

            return gameObject;
        }

        /// <summary>For game methods that take any enum, such as GetAttributeIcon.</summary>
        public static Il2CppSystem.Enum ToGameEnum<T>(this T value) where T : struct, Enum => value.BoxIl2Cpp().Cast<Il2CppSystem.Enum>();

        /// <summary>For game methods that take an IEnumerable. The items are copied now, not when the game reads them.</summary>
        public static Il2CppSystem.Collections.Generic.IEnumerable<T> ToGameEnumerable<T>(this IEnumerable<T> source) =>
            source.ToIl2CppList().Cast<Il2CppSystem.Collections.Generic.IEnumerable<T>>();

        /// <summary>The C# object around a game object can be replaced, so compare the game objects. Takes game interfaces too.</summary>
        public static bool Same(object a, object b) =>
            a is Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase x && b is Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase y ? x.Pointer == y.Pointer : ReferenceEquals(a, b);
    }

    /// <summary>For sets and dictionaries of game objects: the same game object can come in different C# objects.</summary>
    internal sealed class ByPointer : IEqualityComparer<Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase>
    {
        public static readonly ByPointer Comparer = new();

        public bool Equals(Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase a, Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase b) => PortHelpers.Same(a, b);

        public int GetHashCode(Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase value) => value.Pointer.GetHashCode();
    }

    /// <summary>
    /// Background threads that touch anything of the game, even Vector3 math. The game's memory manager has to know a thread before it
    /// allocates there, else the game stops with "Fatal error in GC: Collecting from unknown thread".
    /// A thread stays known until it ends. Taking it off the list after each job made the memory manager finish its whole clean-up at
    /// once (gigabytes) while the game waited: freezes of 0.1 to 2 seconds, about every second. It is marked as a background thread
    /// instead, so the game doesn't wait for it when it closes.
    /// </summary>
    internal static class Worker
    {
        private static void Enter()
        {
            if (IL2CPP.il2cpp_thread_current() != IntPtr.Zero) return;
#pragma warning disable SPT0201 // on purpose, see above
            IL2CPP.il2cpp_thread_attach(IL2CPP.il2cpp_domain_get());
#pragma warning restore SPT0201
            Il2CppSystem.Threading.Thread.CurrentThread.IsBackground = true;
        }


        public static void Attached(Action job)
        {
            Enter();
            job();
        }

        public static System.Threading.Tasks.Task Run(Action job) => System.Threading.Tasks.Task.Run(() => Attached(job));
        public static System.Threading.Tasks.Task<T> Run<T>(Func<T> job) => System.Threading.Tasks.Task.Run(() => { T result = default; Attached(() => result = job()); return result; });
        public static bool Queue(Action job) => System.Threading.ThreadPool.QueueUserWorkItem(_ => Attached(job));
        public static void For(int from, int to, Action<int> body) =>
            System.Threading.Tasks.Parallel.For(from, to, i => { Enter(); body(i); });
    }

    /// <summary>
    /// Use instead of UnityEngine.PlayerPrefs, same storage. SPT 5.0.0 supplies its own GetFloat to the game, and that makes the
    /// C# class of PlayerPrefs throw a TypeInitializationException for every mod. This calls the game's methods without that class.
    /// </summary>
    internal static class GamePrefs
    {
        private static readonly IntPtr Class = IL2CPP.GetIl2CppClass("UnityEngine.CoreModule.dll", "UnityEngine", "PlayerPrefs");

        public static bool HasKey(string key) => Unbox<bool>(Invoke("HasKey", key));
        public static unsafe int GetInt(string key, int defaultValue = 0) => Unbox<int>(Invoke("GetInt", key, (IntPtr)(&defaultValue)));
        public static string GetString(string key, string defaultValue = "") => HasKey(key) ? IL2CPP.Il2CppStringToManaged(Invoke("GetString", key)) : defaultValue;
        public static unsafe void SetInt(string key, int value) => Invoke("SetInt", key, (IntPtr)(&value));
        public static void SetString(string key, string value) => Invoke("SetString", key, IL2CPP.ManagedStringToIl2Cpp(value));
        public static void DeleteKey(string key) => Invoke("DeleteKey", key);
        public static void Save() => Invoke("Save");

        private static unsafe T Unbox<T>(IntPtr boxed) where T : unmanaged => *(T*)IL2CPP.il2cpp_object_unbox(boxed);

        private static unsafe IntPtr Invoke(string method, string key = null, IntPtr value = default)
        {
            var count = key == null ? 0 : value == IntPtr.Zero ? 1 : 2;
            var args = stackalloc IntPtr[] { key == null ? IntPtr.Zero : IL2CPP.ManagedStringToIl2Cpp(key), value };
            var error = IntPtr.Zero;
            var target = Class == IntPtr.Zero ? IntPtr.Zero : IL2CPP.il2cpp_class_get_method_from_name(Class, method, count);
            if (target == IntPtr.Zero)
            {
                throw new MissingMethodException("PlayerPrefs", method); // Invoking it would crash the game
            }

            var result = IL2CPP.il2cpp_runtime_invoke(target, IntPtr.Zero, (void**)args, ref error);
            Il2CppException.RaiseExceptionIfNecessary(error);
            return result;
        }
    }

    /// <summary>
    /// Replaces ConditionalWeakTable for Unity objects. There the entry vanished with the C# wrapper, while the
    /// Unity object lived on. This one keys on the Unity object and drops entries of destroyed objects.
    /// </summary>
    internal sealed class UnityTable<TKey, TValue> where TKey : UnityEngine.Object where TValue : class
    {
        private readonly Dictionary<int, (TKey Key, TValue Value)> _entries = new();
        private int _pruneAt = 256;

        public bool TryGetValue(TKey key, out TValue value)
        {
            var found = _entries.TryGetValue(key.GetInstanceID(), out var entry);
            value = entry.Value;
            return found;
        }

        public void Add(TKey key, TValue value)
        {
            if (_entries.Count >= _pruneAt)
            {
                foreach (var dead in _entries.Where(e => e.Value.Key == null).Select(e => e.Key).ToList())
                {
                    _entries.Remove(dead);
                }

                _pruneAt = Math.Max(256, _entries.Count * 2);
            }

            _entries[key.GetInstanceID()] = (key, value);
        }

        public void Clear() => _entries.Clear();

        public bool Remove(TKey key) => _entries.Remove(key.GetInstanceID());

        public TValue GetValue(TKey key, Func<TKey, TValue> create)
        {
            if (!TryGetValue(key, out var value))
            {
                Add(key, value = create(key));
            }

            return value;
        }

        public TValue GetOrCreateValue(TKey key) => GetValue(key, _ => Activator.CreateInstance<TValue>());
    }

    /// <summary>
    /// Engine methods that write into an array. On 5.0 a C# array passed to one becomes a new game array: the count is right, but the
    /// results stay in that copy. These let the engine write into a game array and copy the results back. Main thread only.
    /// </summary>
    internal static class Fill
    {
        private static class Structs<T> where T : unmanaged
        {
            private static readonly Dictionary<int, Il2CppStructArray<T>> Buffers = new();
            internal static Il2CppStructArray<T> Get(int length) => Buffers.TryGetValue(length, out var buffer) ? buffer : Buffers[length] = new Il2CppStructArray<T>(length);
        }

        private static readonly Dictionary<int, Il2CppReferenceArray<Collider>> Colliders = new();
        private static Il2CppReferenceArray<Collider> Buffer(int length) =>
            Colliders.TryGetValue(length, out var buffer) ? buffer : Colliders[length] = new Il2CppReferenceArray<Collider>(length);

        private static int Back<T>(int count, Il2CppStructArray<T> from, T[] to) where T : unmanaged
        {
            for (var i = 0; i < count; i++) to[i] = from[i];
            return count;
        }

        private static int Back(int count, Il2CppReferenceArray<Collider> from, Collider[] to)
        {
            for (var i = 0; i < count; i++)
            {
                to[i] = from[i];
                from[i] = null; // Keep nothing of a finished raid
            }

            return count;
        }

        public static int RaycastNonAlloc(Vector3 origin, Vector3 direction, RaycastHit[] results, float maxDistance, int layerMask, QueryTriggerInteraction triggers = QueryTriggerInteraction.UseGlobal)
        {
            var buffer = Structs<RaycastHit>.Get(results.Length);
            return Back(Physics.RaycastNonAlloc(origin, direction, buffer, maxDistance, layerMask, triggers), buffer, results);
        }

        public static int SphereCastNonAlloc(Vector3 origin, float radius, Vector3 direction, RaycastHit[] results, float maxDistance, int layerMask, QueryTriggerInteraction triggers = QueryTriggerInteraction.UseGlobal)
        {
            var buffer = Structs<RaycastHit>.Get(results.Length);
            return Back(Physics.SphereCastNonAlloc(origin, radius, direction, buffer, maxDistance, layerMask, triggers), buffer, results);
        }

        public static int CapsuleCastNonAlloc(Vector3 point1, Vector3 point2, float radius, Vector3 direction, RaycastHit[] results, float maxDistance, int layerMask, QueryTriggerInteraction triggers = QueryTriggerInteraction.UseGlobal)
        {
            var buffer = Structs<RaycastHit>.Get(results.Length);
            return Back(Physics.CapsuleCastNonAlloc(point1, point2, radius, direction, buffer, maxDistance, layerMask, triggers), buffer, results);
        }

        public static int OverlapSphereNonAlloc(Vector3 position, float radius, Collider[] results, int layerMask, QueryTriggerInteraction triggers = QueryTriggerInteraction.UseGlobal)
        {
            var buffer = Buffer(results.Length);
            return Back(Physics.OverlapSphereNonAlloc(position, radius, buffer, layerMask, triggers), buffer, results);
        }

        public static int OverlapCapsuleNonAlloc(Vector3 point0, Vector3 point1, float radius, Collider[] results, int layerMask, QueryTriggerInteraction triggers = QueryTriggerInteraction.UseGlobal)
        {
            var buffer = Buffer(results.Length);
            return Back(Physics.OverlapCapsuleNonAlloc(point0, point1, radius, buffer, layerMask, triggers), buffer, results);
        }

        public static int OverlapBoxNonAlloc(Vector3 center, Vector3 halfExtents, Collider[] results, Quaternion orientation, int layerMask, QueryTriggerInteraction triggers = QueryTriggerInteraction.UseGlobal)
        {
            var buffer = Buffer(results.Length);
            return Back(Physics.OverlapBoxNonAlloc(center, halfExtents, buffer, orientation, layerMask, triggers), buffer, results);
        }

        public static int CornersNonAlloc(UnityEngine.AI.NavMeshPath path, Vector3[] results)
        {
            var buffer = Structs<Vector3>.Get(results.Length);
            return Back(path.GetCornersNonAlloc(buffer), buffer, results);
        }

        public static void Probe(UnityEngine.Rendering.SphericalHarmonicsL2 probe, Vector3[] directions, Color[] results)
        {
            var buffer = Structs<Color>.Get(results.Length);
            probe.Evaluate(directions, buffer);
            Back(results.Length, buffer, results);
        }
    }
}
