using System.Runtime.InteropServices;

namespace BearDoIP.Transport.J2534;

/// <summary>The J2534 PASSTHRU_MSG structure (04.04). 4128-byte inline data buffer.</summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct PassThruMsg
{
    public uint ProtocolID;
    public uint RxStatus;
    public uint TxFlags;
    public uint Timestamp;
    public uint DataSize;
    public uint ExtraDataIndex;
    public fixed byte Data[4128];
}

/// <summary>
/// Dynamic loader + P/Invoke delegates for a J2534 Pass-Thru driver DLL (Bosch KTS 560,
/// SDConnect, Actia, …). The DLL path comes from the Windows registry (see
/// <see cref="J2534Registry"/>). J2534 DLLs are __stdcall; most are 32-bit, so build x86.
/// </summary>
public sealed unsafe class J2534Native : IDisposable
{
    private IntPtr _lib;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    public delegate int OpenD(IntPtr pName, out uint deviceId);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    public delegate int CloseD(uint deviceId);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    public delegate int ConnectD(uint deviceId, uint protocolId, uint flags, uint baud, out uint channelId);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    public delegate int DisconnectD(uint channelId);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    public delegate int ReadMsgsD(uint channelId, PassThruMsg* pMsg, ref uint numMsgs, uint timeout);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    public delegate int WriteMsgsD(uint channelId, PassThruMsg* pMsg, ref uint numMsgs, uint timeout);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    public delegate int StartMsgFilterD(uint channelId, uint filterType,
        PassThruMsg* mask, PassThruMsg* pattern, PassThruMsg* flow, out uint filterId);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    public delegate int StopMsgFilterD(uint channelId, uint filterId);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    public delegate int IoctlD(uint handleId, uint ioctlId, IntPtr input, IntPtr output);

    public readonly OpenD PassThruOpen;
    public readonly CloseD PassThruClose;
    public readonly ConnectD PassThruConnect;
    public readonly DisconnectD PassThruDisconnect;
    public readonly ReadMsgsD PassThruReadMsgs;
    public readonly WriteMsgsD PassThruWriteMsgs;
    public readonly StartMsgFilterD PassThruStartMsgFilter;
    public readonly StopMsgFilterD PassThruStopMsgFilter;
    public readonly IoctlD PassThruIoctl;

    public J2534Native(string dllPath)
    {
        _lib = NativeLibrary.Load(dllPath);
        PassThruOpen = Get<OpenD>("PassThruOpen");
        PassThruClose = Get<CloseD>("PassThruClose");
        PassThruConnect = Get<ConnectD>("PassThruConnect");
        PassThruDisconnect = Get<DisconnectD>("PassThruDisconnect");
        PassThruReadMsgs = Get<ReadMsgsD>("PassThruReadMsgs");
        PassThruWriteMsgs = Get<WriteMsgsD>("PassThruWriteMsgs");
        PassThruStartMsgFilter = Get<StartMsgFilterD>("PassThruStartMsgFilter");
        PassThruStopMsgFilter = Get<StopMsgFilterD>("PassThruStopMsgFilter");
        PassThruIoctl = Get<IoctlD>("PassThruIoctl");
    }

    private T Get<T>(string name) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(_lib, name));

    public void Dispose()
    {
        if (_lib != IntPtr.Zero) { NativeLibrary.Free(_lib); _lib = IntPtr.Zero; }
    }
}
