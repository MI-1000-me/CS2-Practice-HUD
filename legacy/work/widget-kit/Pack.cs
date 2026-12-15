using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

// Use the OS packaging API so the compiler probe does not need a second SDK.
public static class LocalMsix
{
    [ComImport, Guid("BEB94909-E451-438B-B5A7-D79E767B75D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFactory
    {
        void CreatePackageWriter(IStream output, ref Settings options, out IWriter writer);
    }
    [ComImport, Guid("9099E33B-246F-41E4-881A-008EB613F858"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IWriter
    {
        void AddPayloadFile([MarshalAs(UnmanagedType.LPWStr)]string name,
            [MarshalAs(UnmanagedType.LPWStr)]string mime, int compression, IStream file);
        void Close(IStream manifest);
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Settings { public int zip32; public IntPtr hash; }
    [DllImport("shlwapi.dll", CharSet=CharSet.Unicode, PreserveSig=false)]
    static extern void SHCreateStreamOnFileEx(string path, uint mode, uint attributes, bool create, IntPtr template, out IStream file);
    [DllImport("urlmon.dll", CharSet=CharSet.Unicode, PreserveSig=false)]
    static extern void CreateUri(string uri, uint flags, UIntPtr context, out IntPtr result);
    static IStream Open(string path, bool write=false)
    {
        IStream stream;
        SHCreateStreamOnFileEx(path,write ? 0x1011u : 0x20u, 0x80, write, IntPtr.Zero, out stream);
        return stream;
    }
    public static void Pack(string folder, string target)
    {
        var factory = (IFactory)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("5842A140-FF9F-4166-8F5C-62F5B7B0C781")));
        var settings = new Settings();
        var output = Open(target,true);
        IWriter writer=null;
        try {
            CreateUri("http://www.w3.org/2001/04/xmlenc#sha256",0,UIntPtr.Zero,out settings.hash);
            factory.CreatePackageWriter(output,ref settings,out writer);
            foreach (string path in Directory.GetFiles(folder,"*",SearchOption.AllDirectories)) {
                var name = path.Substring(folder.Length+1);
                if (name.Equals("AppxManifest.xml",StringComparison.OrdinalIgnoreCase)) continue;
                var payload = Open(path);
                try { writer.AddPayloadFile(name, name.EndsWith(".png") ? "image/png" : "application/octet-stream", 1,payload); }
                finally { Marshal.ReleaseComObject(payload); }
            }
            var manifest = Open(Path.Combine(folder,"AppxManifest.xml"));
            try { writer.Close(manifest); } finally { Marshal.ReleaseComObject(manifest); }
        } finally {
            if (writer!=null) Marshal.ReleaseComObject(writer);
            Marshal.ReleaseComObject(output);
            if (settings.hash!=IntPtr.Zero) Marshal.Release(settings.hash);
            Marshal.ReleaseComObject(factory);
        }
    }
}
