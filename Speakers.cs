using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using System.Runtime.InteropServices;

[StructLayout(LayoutKind.Sequential)]
struct Key
{
    public Guid guid;
    public int id;
}

[StructLayout(LayoutKind.Explicit, Size = 24)]
struct Value
{
    [FieldOffset(0)]
    public ushort type;
    [FieldOffset(8)]
    public IntPtr text;
}

[ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface Props
{
    void Count();
    void At();
    void Get(ref Key key, out Value v);
}

class Speaker
{
    [DllImport("ole32.dll")]
    static extern int PropVariantClear(ref Value v);
    public string Id, Label, Detail;
    public bool Pick;
    public int Period = 480;
    public volatile int Delay;
    public int DefaultDelay
    {
        get
        {
            return 0;
        }
    }

    public static string PathName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DualSpeakers", "choices.txt");
    static string ReadName(Device d)
    {
        Props props;
        d.Store(0, out props);
        try
        {
            Key k = new Key
            {
                guid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"),
                id = 14
            };
            Value v;
            props.Get(ref k, out v);
            try
            {
                return v.type == 31 ? Marshal.PtrToStringUni(v.text) : null;
            }
            finally
            {
                PropVariantClear(ref v);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(props);
        }
    }

    static Dictionary<string, string> stored = new Dictionary<string, string>();
    public static bool CablePresent;
    public static string Preferred;
    public static bool SavedSetReady(List<Speaker> available)
    {
        var ids = stored.Where(p => p.Value.Split('|')[1] == "1").Select(p => p.Key).ToList();
        return ids.Count >= 2 && ids.All(id => available.Any(s => s.Id == id)) &&
            (Preferred == null || ids.Contains(Preferred) || Preferred == Audio.Cable);
    }
    public static List<Speaker> List()
    {
        stored.Clear();
        Preferred = null;
        CablePresent = false;
        Audio.Cable = null;
        if (File.Exists(PathName))
            foreach (string line in File.ReadAllLines(PathName))
            {
                string[] parts = line.Split('|');
                if (parts.Length == 2 && parts[0] == "main")
                    Preferred = parts[1];
                else if (parts.Length == 3)
                    stored[parts[0]] = line;
            }

        Endpoints list;
        Audio.devices.Enum(0, 1, out list);
        List<Speaker> result = new List<Speaker>();
        int count;
        list.Count(out count);
        CablePresent = false;
        for (int i = 0; i < count; i++)
        {
            Device d;
            list.Item(i, out d);
            string id = Audio.ID(d);
            string name = ReadName(d);
            if (String.IsNullOrEmpty(name))
                continue;
            if (name.IndexOf("VB-Audio Virtual Cable", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                // Exclude all aliases of the cable, including the 16-channel endpoint.
                if (name.StartsWith("CABLE Input (", StringComparison.OrdinalIgnoreCase))
                {
                    Audio.Cable = id;
                    CablePresent = true;
                }

                continue;
            }

            int sep = name.LastIndexOf(" (", StringComparison.Ordinal);
            Speaker s = new Speaker
            {
                Id = id,
                Period = Audio.PreferredPeriod(id),
                Label = sep > 0 ? name.Substring(0, sep) : name,
                Detail = sep > 0 ? name.Substring(sep + 2).TrimEnd(')') : "Windows audio output"
            };
            s.Pick = false;
            s.Delay = s.DefaultDelay;
            if (stored.ContainsKey(id))
            {
                string[] vals = stored[id].Split('|');
                s.Pick = vals[1] == "1";
                int delay;
                if (int.TryParse(vals[2], out delay))
                    s.Delay = Math.Max(-800, Math.Min(50000, delay));
            }

            result.Add(s);
        }

        Marshal.ReleaseComObject(list);
        if (stored.Count == 0 && result.Count == 2)
            foreach (var speaker in result)
                speaker.Pick = true;
        return result.OrderBy(s => s.Label).ToList();
    }

    public static void Save(IEnumerable<Speaker> items)
    {
        foreach (var s in items)
            stored[s.Id] = s.Id + "|" + (s.Pick ? "1" : "0") + "|" + s.Delay;
        Directory.CreateDirectory(Path.GetDirectoryName(PathName));
        var lines = stored.Values.ToList();
        if (Preferred != null) lines.Add("main|" + Preferred);
        File.WriteAllLines(PathName, lines.ToArray());
    }
}
