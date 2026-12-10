using System;
using System.Text;

namespace HunterSlice;

// a game method looked up once on first use, so hot paths do not search the type database by name
sealed unsafe class GameMethod(string type, string signature)
{
    nint _handle;
    volatile bool _resolved;

    public nint Handle
    {
        get
        {
            if (_resolved || !Sdk.Ready) return _handle;
            _handle = Sdk.FindMethod(type, signature);
            if (_handle == 0) Log.Info("method " + type + "::" + signature + " not found");
            _resolved = true;
            return _handle;
        }
    }

    // game thread only; null when the method is missing or the game threw
    public ulong? TryCall(ulong self, ReadOnlySpan<nint> args = default)
    {
        nint handle = Handle;
        return handle == 0 ? null : Sdk.Invoke(handle, (nint)self, args);
    }

    public ulong Call(ulong self, ReadOnlySpan<nint> args = default) => TryCall(self, args) ?? 0;

    // instance call that skips a null object
    public ulong On(ulong self) => self == 0 ? 0 : Call(self);

    public ulong Static(ReadOnlySpan<nint> args = default) => Call(0, args);

    // for value type returns such as System.Guid, result needs 136 bytes
    public bool Into(ulong self, ReadOnlySpan<nint> args, byte* result)
    {
        nint handle = Handle;
        return handle != 0 && Sdk.InvokeInto(handle, (nint)self, args, result);
    }
}

// a field offset looked up once, with the known offset as fallback when the type database lacks it
sealed unsafe class GameField(string type, string field, int fallback)
{
    int _offset = int.MinValue;

    public int Offset => _offset != int.MinValue || !Sdk.Ready ? (_offset == int.MinValue ? fallback : _offset) : _offset = Sdk.FieldOffset(type, field, fallback);

    public bool Exists => Offset >= 0;

    // raw read for game objects the caller knows are alive, as inside a hook
    public T Get<T>(ulong obj) where T : unmanaged => *(T*)(obj + (ulong)Offset);

    public ulong Ptr(ulong obj) => obj == 0 || !Exists ? 0 : Mem.Ptr(obj + (ulong)Offset);

    public int? I32(ulong obj) => obj == 0 || !Exists ? null : Mem.I32(obj + (ulong)Offset);
}

// a managed singleton, its name encoded once
sealed unsafe class GameSingleton(string name)
{
    readonly byte[] _name = Encoding.UTF8.GetBytes(name + "\0");

    public ulong Get()
    {
        fixed (byte* text = _name) return Host.ManagedSingleton(text);
    }
}
