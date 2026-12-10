using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace HunterSlice;

// REFramework's native SDK interfaces, layouts of include/reframework/API.h
static unsafe class Sdk
{
#pragma warning disable CS0649
    public struct Data
    {
        public Functions* Functions;
        public Tdb* Tdb;
        public TypeDefinition* TypeDefinition;
        public Method* Method;
        public Field* Field;
        public nint Property;
        public ManagedObject* ManagedObject;
    }

    public struct Functions
    {
        public delegate* unmanaged<nint> GetTdb;
        public nint GetResourceManager, GetVmContext, TypeOf;
        public delegate* unmanaged<byte*, nint> GetManagedSingleton;
        public nint GetNativeSingleton, GetManagedSingletons, GetNativeSingletons, CreateManagedString, CreateManagedStringNormal;
        public delegate* unmanaged<nint, nint, nint, byte, uint> AddHook;
        public delegate* unmanaged<nint, uint, void> RemoveHook;
    }

    public struct Tdb
    {
        public nint GetNumTypes, GetNumMethods, GetNumFields, GetNumProperties, GetStringsSize, GetRawDataSize, GetStringDatabase, GetRawDatabase;
        public nint GetTypeAt;
        public delegate* unmanaged<nint, byte*, nint> FindType;
        public nint FindTypeByFqn, GetMethod;
        public delegate* unmanaged<nint, byte*, byte*, nint> FindMethod;
        public nint GetField;
        public delegate* unmanaged<nint, byte*, byte*, nint> FindField;
    }

    public struct TypeDefinition
    {
        public nint GetIndex, GetSize, GetValuetypeSize, GetFqn;
        public delegate* unmanaged<nint, byte*> GetName;
        public delegate* unmanaged<nint, byte*> GetNamespace;
        public nint GetFullName, HasFieldptrOffset, GetFieldptrOffset, GetNumMethods, GetNumFields, GetNumProperties, IsDerivedFrom;
        public delegate* unmanaged<nint, byte*, byte> IsDerivedFromByName;
    }

    public struct Method
    {
        public delegate* unmanaged<nint, nint, nint*, uint, byte*, uint, int> Invoke;
    }

    public struct Field
    {
        public nint GetName, GetDeclaringType, GetFieldType;
        public delegate* unmanaged<nint, uint> GetOffsetFromBase;
    }

    public struct ManagedObject
    {
        public nint AddRef, Release;
        public delegate* unmanaged<nint, nint> GetTypeDefinition;
    }
#pragma warning restore CS0649

    static Data* s_data;
    static nint s_tdb;

    public static bool Ready => s_data != null;

    public static void Initialize(Data* data) => s_data = data;

    static nint TdbHandle => s_tdb != 0 ? s_tdb : s_tdb = s_data->Functions->GetTdb();

    static byte[] Utf8(string text)
    {
        var bytes = new byte[Encoding.UTF8.GetByteCount(text) + 1];
        Encoding.UTF8.GetBytes(text, bytes);
        return bytes;
    }

    public static nint FindType(string name)
    {
        if (!Ready) return 0;
        fixed (byte* text = Utf8(name)) return s_data->Tdb->FindType(TdbHandle, text);
    }

    public static nint FindMethod(string type, string signature)
    {
        if (!Ready) return 0;
        fixed (byte* t = Utf8(type), s = Utf8(signature)) return s_data->Tdb->FindMethod(TdbHandle, t, s);
    }

    public static int FieldOffset(string type, string field, int fallback)
    {
        if (!Ready) return fallback;
        nint handle;
        fixed (byte* t = Utf8(type), f = Utf8(field)) handle = s_data->Tdb->FindField(TdbHandle, t, f);
        if (handle == 0)
        {
            Log.Info("field " + type + "." + field + " not found, using 0x" + fallback.ToString("X"));
            return fallback;
        }
        return (int)s_data->Field->GetOffsetFromBase(handle);
    }

    public static uint AddHook(nint method, delegate* unmanaged<int, nint*, nint*, ulong, int> pre, delegate* unmanaged<nint*, nint, ulong, void> post) =>
        s_data->Functions->AddHook(method, (nint)pre, (nint)post, 0);

    public static void RemoveHook(nint method, uint id) => s_data->Functions->RemoveHook(method, id);

    public static nint TypeOf(nint obj) => obj == 0 ? 0 : s_data->ManagedObject->GetTypeDefinition(obj);

    public static string TypeName(nint type) => type == 0 ? null : Marshal.PtrToStringUTF8((nint)s_data->TypeDefinition->GetName(type));

    public static string FullTypeName(nint type)
    {
        if (type == 0) return null;
        string ns = Marshal.PtrToStringUTF8((nint)s_data->TypeDefinition->GetNamespace(type));
        string name = TypeName(type);
        return string.IsNullOrEmpty(ns) ? name : ns + "." + name;
    }

    public static bool IsDerivedFrom(nint type, string name)
    {
        if (type == 0) return false;
        fixed (byte* text = Utf8(name)) return s_data->TypeDefinition->IsDerivedFromByName(type, text) != 0;
    }

    // game thread only; returns the raw return value (object pointer or primitive), null on failure or a game exception
    public static ulong? Invoke(nint method, nint self, ReadOnlySpan<nint> args)
    {
        if (!Ready || method == 0) return null;
        byte* result = stackalloc byte[136];
        new Span<byte>(result, 136).Clear();
        int status;
        fixed (nint* argv = args) status = s_data->Method->Invoke(method, self, argv, (uint)(args.Length * sizeof(nint)), result, 136);
        return status == 0 ? *(ulong*)result : null;
    }

    // for value type returns such as System.Guid, result needs 136 bytes
    public static bool InvokeInto(nint method, nint self, ReadOnlySpan<nint> args, byte* result)
    {
        if (!Ready || method == 0) return false;
        new Span<byte>(result, 136).Clear();
        int status;
        fixed (nint* argv = args) status = s_data->Method->Invoke(method, self, argv, (uint)(args.Length * sizeof(nint)), result, 136);
        return status == 0;
    }

    public static string ManagedString(ulong obj, int maxChars = 512)
    {
        if (obj == 0) return null;
        int? length = Mem.I32(obj + 0x10);
        if (length is not int count || count < 0 || count > maxChars) return null;
        if (count == 0) return "";
        var buffer = new byte[count * 2];
        return Mem.Bytes(obj + 0x14, buffer, buffer.Length) ? Encoding.Unicode.GetString(buffer) : null;
    }

    static readonly Dictionary<string, nint> s_methods = [];

    public static nint CachedMethod(string type, string signature)
    {
        string key = type + "::" + signature;
        lock (s_methods)
        {
            if (s_methods.TryGetValue(key, out nint method)) return method;
            method = FindMethod(type, signature);
            if (method == 0) Log.Info("method " + key + " not found");
            s_methods[key] = method;
            return method;
        }
    }
}
