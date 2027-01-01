using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Diagnostics;

[ComImport, Guid("bcde0395-e52f-467c-8e3d-c4579291692e")]
class Enumerator
{
}

[ComImport, Guid("a95664d2-9614-4f35-a746-de8db63617e6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface Devices
{
    void Enum(int flow, int mask, out Endpoints c);
    void Default(int f, int role, out Device d);
    void Get([MarshalAs(UnmanagedType.LPWStr)] string id, out Device d);
}

[ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface Endpoints
{
    void Count(out int n);
    void Item(int index, out Device device);
}

[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface Device
{
    void Activate(ref Guid g, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
    void Store(int access, out Props props);
    void Id([MarshalAs(UnmanagedType.LPWStr)] out string id);
    void State(out int s);
}

[ComImport, Guid("1cb9ad4c-dbfa-4c32-b178-c2f568a703b2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface Client
{
    void Init(int mode, uint flags, long dur, long period, IntPtr fmt, IntPtr sess);
    void Size(out int size);
    void Latency(out long latency);
    void Pad(out int n);
    void Supported();
    void Mix(out IntPtr fmt);
    void Period(out long def, out long min);
    void Start();
    void Stop();
    void Reset();
    void Event(IntPtr e);
    void Service(ref Guid g, [MarshalAs(UnmanagedType.IUnknown)] out object o);
}

// IAudioClient3 extends IAudioClient (12 slots) and IAudioClient2 (3 slots).
[ComImport, Guid("7ED4EE07-8E67-4CD4-8C1A-2B7A5987AD42"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface Client3
{
    void A(); void B(); void C(); void D(); void E(); void F();
    void G(); void H(); void I(); void J(); void K(); void L();
    void M(); void N(); void O();
    void Periods(IntPtr format, out int normal, out int step, out int minimum, out int maximum);
    void Current(out IntPtr format, out int frames);
    void Init(uint flags, int frames, IntPtr format, IntPtr session);
}

[ComImport, Guid("c8adbd64-e71e-48a0-a4de-185c395cd317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface Capture
{
    void Get(out IntPtr data, out int n, out int flags, out ulong pos, out ulong qpc);
    void Release(int n);
    void Next(out int n);
}

[ComImport, Guid("f294acfc-3146-4483-a7bf-addca7c260e2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface Render
{
    void Get(int n, out IntPtr data);
    void Release(int n, int flags);
}

[ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface Volume
{
    void A();
    void B();
    void C();
    void D();
    void E();
    void Db(out float v);
    void Scalar(out float v);
    void F();
    void G();
    void H();
    void I();
    void J();
    void Muted(out int m);
}

[ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface Meter
{
    void Peak(out float p);
}

[ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
class PolicyClass
{
}

[ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface Policy
{
    void A();
    void B();
    void C();
    void D();
    void E();
    void F();
    void G();
    void H();
    void I();
    void J();
    void SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
}

class Audio
{
    public static string Cable;
    [ThreadStatic]
    static Devices local;
    public static Devices devices
    {
        get
        {
            return local ?? (local = (Devices)new Enumerator());
        }
    }

    [ThreadStatic]
    public static System.Collections.Generic.List<object> resources;
    public static void ReleaseStreams()
    {
        if (resources == null)
            return;
        resources.Reverse();
        foreach (object item in resources)
        {
            try
            {
                if (item is Client)
                    ((Client)item).Stop();
            }
            catch
            {
            }

            try
            {
                Marshal.ReleaseComObject(item);
            }
            catch
            {
            }
        }

        resources = null;
    }

    public static string ID(Device d)
    {
        string id;
        d.Id(out id);
        return id.ToLowerInvariant();
    }

    public static string Default(int r)
    {
        Device d;
        devices.Default(0, r, out d);
        return ID(d);
    }

    public static T Activate<T>(Device d)
    {
        object o;
        Guid g = typeof(T).GUID;
        d.Activate(ref g, 23, IntPtr.Zero, out o);
        return (T)o;
    }

    public T Service<T>()
    {
        object o;
        Guid g = typeof(T).GUID;
        client.Service(ref g, out o);
        if (resources != null)
            resources.Add(o);
        return (T)o;
    }

    public Client client;
    public int rate, ch, bits, tag, size;
    public int period = 480;
    public IntPtr fmt;
    public Device device;
    public Audio(string id)
    {
        devices.Get(id, out device);
        client = Activate<Client>(device);
        if (resources != null)
            resources.Add(client);
        client.Mix(out fmt);
        tag = (ushort)Marshal.ReadInt16(fmt);
        ch = Marshal.ReadInt16(fmt, 2);
        rate = Marshal.ReadInt32(fmt, 4);
        bits = Marshal.ReadInt16(fmt, 14);
        if (tag == 65534)
            tag = Marshal.ReadInt32(fmt, 24);
    }

    public int SmallestPeriod()
    {
        if (rate != 48000 || ch != 2 || bits != 32 || tag != 3)
            return 480;
        try
        {
            int normal, step, minimum, maximum;
            ((Client3)client).Periods(fmt, out normal, out step, out minimum, out maximum);
            if (minimum > 0 && step > 0 && minimum < normal)
                return Math.Min(normal, ((Math.Max(minimum, 128) + step - 1) / step) * step);
        }
        catch (InvalidCastException) { }
        catch (COMException) { }
        return 480;
    }

    public static int PreferredPeriod(string id)
    {
        try
        {
            Audio a = new Audio(id);
            try { return a.SmallestPeriod(); }
            finally { Marshal.FreeCoTaskMem(a.fmt); Marshal.ReleaseComObject(a.client); }
        }
        catch (COMException) { return 480; }
    }

    public void Open(bool loop, bool fast = false)
    {
        try
        {
            if (fast && !loop)
            {
                int requested = SmallestPeriod();
                if (requested < 480)
                {
                    try
                    {
                        ((Client3)client).Init(0, requested, fmt, IntPtr.Zero);
                        period = requested;
                        client.Size(out size);
                        return;
                    }
                    catch (COMException)
                    {
                        // An existing audio session can lock the engine period.
                        client = Activate<Client>(device);
                        if (resources != null) resources.Add(client);
                        period = 480;
                    }
                }
            }
            uint flags = loop ? 0x20000u : 0u;
            if (!loop && (ch != 2 || rate != 48000 || bits != 32 || tag != 3))
            {
                // Ask the Windows audio engine to convert 48 kHz stereo to this endpoint's mix.
                flags = 0x88000000u;
                Marshal.WriteInt16(fmt, 0, 3);
                Marshal.WriteInt16(fmt, 2, 2);
                Marshal.WriteInt32(fmt, 4, 48000);
                Marshal.WriteInt32(fmt, 8, 384000);
                Marshal.WriteInt16(fmt, 12, 8);
                Marshal.WriteInt16(fmt, 14, 32);
                Marshal.WriteInt16(fmt, 16, 0);
            }

            client.Init(0, flags, 1000000, 0, fmt, IntPtr.Zero);
            client.Size(out size);
        }
        finally
        {
            Marshal.FreeCoTaskMem(fmt);
            fmt = IntPtr.Zero;
        }
    }
}
