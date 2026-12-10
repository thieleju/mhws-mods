using System;
using System.Runtime.InteropServices;
using System.Text;

namespace HunterSlice;

// reads of the game's memory that fail instead of crashing on bad pointers
static class Mem
{
    [DllImport("kernel32.dll")]
    static extern bool ReadProcessMemory(IntPtr process, IntPtr address, ref long buffer, IntPtr size, IntPtr bytesRead);

    [DllImport("kernel32.dll")]
    static extern bool ReadProcessMemory(IntPtr process, IntPtr address, byte[] buffer, IntPtr size, IntPtr bytesRead);

    static readonly IntPtr Self = new(-1);

    public static ulong Base;
    public static ulong ImageSize;
    public static long ReadCount;
    public static string Failure;

    static bool Plausible(ulong address) => address is >= 0x10000 and < 0x7FFFFFFFFFFF;

    static bool Raw(ulong address, int size, out long value)
    {
        value = 0;
        if (!Plausible(address)) return false;
        ReadCount++;
        return ReadProcessMemory(Self, new IntPtr((long)address), ref value, size, IntPtr.Zero);
    }

    public static ulong Ptr(ulong address)
    {
        if (!Raw(address, 8, out long value)) return 0;
        ulong pointer = (ulong)value;
        return Plausible(pointer) ? pointer : 0;
    }

    public static int? I32(ulong address) => Raw(address, 4, out long v) ? (int)v : null;
    public static byte? U8(ulong address) => Raw(address, 1, out long v) ? (byte)v : null;
    public static long? I64(ulong address) => Raw(address, 8, out long v) ? v : null;

    public static float? F32(ulong address) => Raw(address, 4, out long v) ? BitConverter.Int32BitsToSingle((int)v) : null;

    public static bool Bytes(ulong address, byte[] buffer, int length)
    {
        if (!Plausible(address) || length <= 0 || length > buffer.Length) return false;
        ReadCount++;
        return ReadProcessMemory(Self, new IntPtr((long)address), buffer, length, IntPtr.Zero);
    }

    static bool StaticAddress(AddressMap map, string name, int size, out ulong address)
    {
        address = 0;
        if (map == null || !map.Addresses.TryGetValue(name, out long rva)) return false;
        if (rva < 0 || (ulong)rva + (ulong)size > ImageSize) return false;
        address = Base + (ulong)rva;
        return true;
    }

    public static ulong StaticOf(AddressMap map, string name) =>
        StaticAddress(map, name, 8, out ulong address) ? Ptr(address) : 0;

    public static ulong Static(string name)
    {
        ulong value = StaticOf(AddressMap.Active, name);
        if (value == 0) Failure = "static '" + name + "' unresolved";
        return value;
    }

    public static bool StaticBytes(string name, byte[] buffer) =>
        StaticAddress(AddressMap.Active, name, 16, out ulong address) && Bytes(address, buffer, 16);

    // *addr + off per step, returns the final address
    static ulong Walk(ulong obj, int[] offsets)
    {
        if (obj == 0 || offsets.Length == 0) return 0;
        for (int i = 0; i < offsets.Length - 1; i++)
        {
            obj = Ptr(obj + (ulong)offsets[i]);
            if (obj == 0) return 0;
        }
        return obj + (ulong)offsets[^1];
    }

    public static ulong Read(string staticName, int[] offsets) => Walk(Static(staticName), offsets);
    public static ulong ReadFrom(ulong address, int[] offsets) => Walk(Ptr(address), offsets);

    public static int? ReadPtrI32(ulong obj, int[] offsets)
    {
        ulong address = Walk(obj, offsets);
        return address != 0 ? I32(address) : null;
    }

    // *(addr + off) per step, returns the last value read
    public static ulong ReadPtr(ulong obj, int[] offsets)
    {
        ulong value = obj;
        foreach (int offset in offsets)
        {
            if (value == 0) return 0;
            value = Ptr(value + (ulong)offset);
        }
        return value;
    }

    public static int ArrayLength(ulong array) => array == 0 ? 0 : I32(array + 0x1C) ?? 0;

    static readonly byte[] s_stringBuffer = new byte[256];

    public static string String(ulong obj, int maxChars = 64)
    {
        if (obj == 0) return null;
        int? length = I32(obj + 0x10);
        if (length == null) return null;
        int count = Math.Max(0, Math.Min(length.Value, Math.Min(maxChars, s_stringBuffer.Length / 2)));
        if (count == 0) return "";
        if (!Bytes(obj + 0x14, s_stringBuffer, count * 2)) return null;
        string text = Encoding.Unicode.GetString(s_stringBuffer, 0, count * 2);
        int end = text.IndexOf('\0');
        return end >= 0 ? text[..end] : text;
    }
}
