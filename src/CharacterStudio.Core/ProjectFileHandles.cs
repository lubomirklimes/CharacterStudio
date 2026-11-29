using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using Microsoft.Win32.SafeHandles;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;

namespace CharacterStudio.Core;

/// <summary>
/// Windows per-file reads for revision passes. A file is opened once without following a reparse point,
/// and its size, write time, attributes and security descriptor are then read from that handle. Before,
/// each of those was a separate path lookup, and the link check and the open were separate steps.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class ProjectFileHandles
{
    const uint GenericRead=0x80000000,OpenExisting=3,OpenReparsePoint=0x00200000,SequentialScan=0x08000000;

    public static FileStream OpenNoFollow(string path)
    {
        var handle=CreateFileW(path,GenericRead,(uint)FileShare.Read,0,OpenExisting,OpenReparsePoint|SequentialScan,0);
        if(handle.IsInvalid)
        {
            int error=Marshal.GetLastPInvokeError();handle.Dispose();
            throw Marshal.GetExceptionForHR(unchecked((int)(0x80070000u|(uint)error)))??new IOException("Cannot open "+path);
        }
        return new FileStream(handle,FileAccess.Read,1);
    }

    public static (long Length,long WriteTicks,FileAttributes Attributes) Info(FileStream file)
    {
        if(!GetFileInformationByHandle(file.SafeFileHandle,out var info))
            throw Marshal.GetExceptionForHR(unchecked((int)(0x80070000u|(uint)Marshal.GetLastPInvokeError())))??new IOException("Cannot read file information.");
        long write=DateTime.FromFileTimeUtc(((long)info.WriteHigh<<32)|info.WriteLow).Ticks;
        return (((long)info.SizeHigh<<32)|info.SizeLow,write,(FileAttributes)info.Attributes);
    }

    /// <summary>Same descriptor text and same fallback as <see cref="ProjectSaveMetadata.Identity"/>, read from the open handle.</summary>
    public static string Identity(FileStream file)
    {
        try {return file.GetAccessControl().GetSecurityDescriptorSddlForm(AccessControlSections.Access|AccessControlSections.Owner|AccessControlSections.Group);}
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or System.Security.SecurityException){return "security-unavailable";}
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Information
    {
        public uint Attributes,CreatedLow,CreatedHigh,AccessedLow,AccessedHigh,WriteLow,WriteHigh,Volume,SizeHigh,SizeLow,Links,IndexHigh,IndexLow;
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true,ExactSpelling=true)]
    static extern SafeFileHandle CreateFileW(string name,uint access,uint share,nint security,uint creation,uint flags,nint template);
    [DllImport("kernel32.dll",SetLastError=true,ExactSpelling=true)]
    [return:MarshalAs(UnmanagedType.Bool)] static extern bool GetFileInformationByHandle(SafeFileHandle file,out Information information);
}
