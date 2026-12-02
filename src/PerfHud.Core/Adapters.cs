using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace PerfHud.Core;

// IDXGIFactory1::EnumAdapters1 and IDXGIAdapter1::GetDesc1.
internal static class Adapters
{
    internal record Adapter(string Name, uint Vendor, string Luid, double Dedicated, (uint Bus,uint Device,uint Function)? Pci);
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    struct Description
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=128)] public string Name;
        public uint Vendor, Device, Subsystem, Revision;
        public nuint Dedicated, System, Shared;
        public uint LuidLow, LuidHigh, Flags;
    }
    [DllImport("dxgi.dll")] static extern int CreateDXGIFactory1(in Guid iid, out IntPtr factory);
    [StructLayout(LayoutKind.Sequential)] struct OpenAdapter { public uint Low, High, Handle; }
    [StructLayout(LayoutKind.Sequential)] struct Query { public uint Handle, Kind; public IntPtr Data; public uint Size; }
    [DllImport("gdi32.dll")] static extern int D3DKMTOpenAdapterFromLuid(ref OpenAdapter open);
    [DllImport("gdi32.dll")] static extern int D3DKMTQueryAdapterInfo(ref Query query);
    [DllImport("gdi32.dll")] static extern int D3DKMTCloseAdapter(in uint handle);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Enumerate(IntPtr factory, uint index, out IntPtr adapter);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Describe(IntPtr adapter, out Description desc);
    static T Slot<T>(IntPtr com, int slot) where T:Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(com), slot * IntPtr.Size));

    public static List<Adapter> Read()
    {
        List<Adapter> list = [];
        var iid = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
        if (CreateDXGIFactory1(iid,out var factory) < 0) return list;
        try
        {
            var enumerate = Slot<Enumerate>(factory,12);
            for (uint index=0; enumerate(factory,index,out var adapter)>=0; index++)
            {
                try
                {
                    if(Slot<Describe>(adapter,10)(adapter,out var d)>=0 && (d.Flags & 2)==0)
                        list.Add(new(d.Name,d.Vendor,$"0x{d.LuidHigh:x8}_0x{d.LuidLow:x8}",d.Dedicated,FindPci(d.LuidLow,d.LuidHigh)));
                }
                finally { Marshal.Release(adapter); }
            }
        }
        finally { Marshal.Release(factory); }
        return list;
    }

    static (uint,uint,uint)? FindPci(uint low,uint high)
    {
        var open=new OpenAdapter{Low=low,High=high};
        if(D3DKMTOpenAdapterFromLuid(ref open)!=0)return null;
        var address=Marshal.AllocHGlobal(12);
        try
        {
            var q=new Query{Handle=open.Handle,Kind=6,Data=address,Size=12}; // KMTQAITYPE_ADAPTERADDRESS
            if(D3DKMTQueryAdapterInfo(ref q)!=0)return null;
            uint bus=(uint)Marshal.ReadInt32(address),device=(uint)Marshal.ReadInt32(address,4),function=(uint)Marshal.ReadInt32(address,8);
            return bus<=255&&device<=31&&function<=7?(bus,device,function):null;
        }
        finally{Marshal.FreeHGlobal(address);D3DKMTCloseAdapter(open.Handle);}
    }
}

