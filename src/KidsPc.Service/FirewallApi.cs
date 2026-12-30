using System.Runtime.InteropServices;

namespace KidsPc.Service;

// The parts of netfw.h that InternetSwitch uses. COM calls the members by position, so their order, and the
// ones that nobody uses, matter. Nothing after the last one used is listed.

[ComImport, Guid("98325047-C671-4174-8D81-DEFCD3F03186"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
internal interface INetFwPolicy2
{
    int CurrentProfileTypes { get; }
    [return: MarshalAs(UnmanagedType.VariantBool)] bool GetFirewallEnabled(int profile);
    void SetFirewallEnabled(int profile, [MarshalAs(UnmanagedType.VariantBool)] bool enabled);
    [return: MarshalAs(UnmanagedType.Struct)] object? GetExcludedInterfaces(int profile);
    void SetExcludedInterfaces(int profile, [MarshalAs(UnmanagedType.Struct)] object? interfaces);
    [return: MarshalAs(UnmanagedType.VariantBool)] bool GetBlockAllInboundTraffic(int profile);
    void SetBlockAllInboundTraffic(int profile, [MarshalAs(UnmanagedType.VariantBool)] bool block);
    [return: MarshalAs(UnmanagedType.VariantBool)] bool GetNotificationsDisabled(int profile);
    void SetNotificationsDisabled(int profile, [MarshalAs(UnmanagedType.VariantBool)] bool disabled);
    [return: MarshalAs(UnmanagedType.VariantBool)] bool GetUnicastResponsesToMulticastBroadcastDisabled(int profile);
    void SetUnicastResponsesToMulticastBroadcastDisabled(int profile, [MarshalAs(UnmanagedType.VariantBool)] bool disabled);
    INetFwRules Rules { get; }
}

[ComImport, Guid("9C4C6277-5027-441E-AFAE-CA1F542DA009"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
internal interface INetFwRules
{
    int Count { get; }
    void Add(INetFwRule rule);
    void Remove([MarshalAs(UnmanagedType.BStr)] string name);
    INetFwRule Item([MarshalAs(UnmanagedType.BStr)] string name);
    [return: MarshalAs(UnmanagedType.IUnknown)] object GetNewEnum();
}

[ComImport, Guid("AF230D27-BABA-4E42-ACED-F524F22CFCE2"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
internal interface INetFwRule
{
    string? Name { [return: MarshalAs(UnmanagedType.BStr)] get; [param: MarshalAs(UnmanagedType.BStr)] set; }
    string? Description { [return: MarshalAs(UnmanagedType.BStr)] get; [param: MarshalAs(UnmanagedType.BStr)] set; }
    string? ApplicationName { [return: MarshalAs(UnmanagedType.BStr)] get; [param: MarshalAs(UnmanagedType.BStr)] set; }
    string? ServiceName { [return: MarshalAs(UnmanagedType.BStr)] get; [param: MarshalAs(UnmanagedType.BStr)] set; }
    int Protocol { get; set; }
    string? LocalPorts { [return: MarshalAs(UnmanagedType.BStr)] get; [param: MarshalAs(UnmanagedType.BStr)] set; }
    string? RemotePorts { [return: MarshalAs(UnmanagedType.BStr)] get; [param: MarshalAs(UnmanagedType.BStr)] set; }
    string? LocalAddresses { [return: MarshalAs(UnmanagedType.BStr)] get; [param: MarshalAs(UnmanagedType.BStr)] set; }
    string? RemoteAddresses { [return: MarshalAs(UnmanagedType.BStr)] get; [param: MarshalAs(UnmanagedType.BStr)] set; }
    string? IcmpTypesAndCodes { [return: MarshalAs(UnmanagedType.BStr)] get; [param: MarshalAs(UnmanagedType.BStr)] set; }
    int Direction { get; set; }
    object? Interfaces { [return: MarshalAs(UnmanagedType.Struct)] get; [param: MarshalAs(UnmanagedType.Struct)] set; }
    string? InterfaceTypes { [return: MarshalAs(UnmanagedType.BStr)] get; [param: MarshalAs(UnmanagedType.BStr)] set; }
    bool Enabled { [return: MarshalAs(UnmanagedType.VariantBool)] get; [param: MarshalAs(UnmanagedType.VariantBool)] set; }
    string? Grouping { [return: MarshalAs(UnmanagedType.BStr)] get; [param: MarshalAs(UnmanagedType.BStr)] set; }
    int Profiles { get; set; }
    bool EdgeTraversal { [return: MarshalAs(UnmanagedType.VariantBool)] get; [param: MarshalAs(UnmanagedType.VariantBool)] set; }
    int Action { get; set; }
}
