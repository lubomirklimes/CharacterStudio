using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;

namespace CharacterStudio.Core;

// A generation must not silently shed security metadata or named-stream user data.
// Unsupported filesystem metadata is a Save As diagnostic, never permission to discard it.
internal static class ProjectSaveMetadata
{
    const FileAttributes Ordinary=FileAttributes.Archive|FileAttributes.Normal|FileAttributes.Directory;

    public static string Identity(string path)
    {
        if(OperatingSystem.IsWindows())
        {
            try {return WindowsSecurity(path).GetSecurityDescriptorSddlForm(AccessControlSections.Access|AccessControlSections.Owner|AccessControlSections.Group);}
            catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or System.Security.SecurityException){return "security-unavailable";}
        }
        if(!OperatingSystem.IsWindows())return ((int)File.GetUnixFileMode(path)).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return "";
    }

    public static Dictionary<string,string> Validate(string root,IReadOnlyList<(string Relative,bool Directory)> entries,CancellationToken cancellation)
    {
        var result=new Dictionary<string,string>(StringComparer.Ordinal);
        string[] relatives=new[]{""}.Concat(entries.Select(e=>e.Relative)).ToArray();var identities=new string[relatives.Length];
        var links=new ProjectPaths.LinkGuard(root);
        // Same per-entry checks as a sequential loop; the first failing entry in order is the one reported.
        ProjectParallel.For(relatives.Length,cancellation,i=>identities[i]=Check(root,relatives[i],links));
        links.Recheck();
        for(int i=0;i<relatives.Length;i++)result.Add(relatives[i],identities[i]);
        return result;
    }

    static string Check(string root,string relative,ProjectPaths.LinkGuard links)
    {
            string path=relative.Length==0?root:Path.Combine(root,relative);links.Check(path);
            var attributes=File.GetAttributes(path);
            if(relative.Length==0&&!OperatingSystem.IsWindows())attributes&=~FileAttributes.Hidden;
            if((attributes&~Ordinary)!=0)
                throw new IOException("Same-folder Save cannot preserve unsupported filesystem attributes on "+(relative.Length==0?"the project folder":relative)+" ("+attributes+"). Use Save As to a new ordinary folder.");
            if(OperatingSystem.IsWindows())
            {
                CheckStreams(path);
                var security=WindowsSecurity(path);
                if(security.AreAccessRulesProtected||security.GetAccessRules(true,false,typeof(SecurityIdentifier)).Count!=0)
                    throw new IOException("Same-folder Save cannot replace custom or protected permissions on "+(relative.Length==0?"the project folder":relative)+". Use Save As to a new ordinary folder.");
                return security.GetSecurityDescriptorSddlForm(AccessControlSections.Access|AccessControlSections.Owner|AccessControlSections.Group);
            }
            return Identity(path);
    }

    public static void RequireEquivalent(IReadOnlyDictionary<string,string> previous,IReadOnlyDictionary<string,string> next)
    {
        foreach(var entry in next)
            if(previous.TryGetValue(entry.Key,out string? identity)&&identity!=entry.Value)
                throw new IOException("Staged project filesystem permissions differ from the current project ("+(entry.Key.Length==0?"project folder":entry.Key)+"). Existing data was preserved; use Save As instead.");
    }

    [SupportedOSPlatform("windows")]
    static FileSystemSecurity WindowsSecurity(string path)=>Directory.Exists(path)?
        new DirectoryInfo(path).GetAccessControl(AccessControlSections.Access|AccessControlSections.Owner|AccessControlSections.Group):
        new FileInfo(path).GetAccessControl(AccessControlSections.Access|AccessControlSections.Owner|AccessControlSections.Group);

    [SupportedOSPlatform("windows")]
    static void CheckStreams(string path)
    {
        nint handle=FindFirstStreamW(path,0,out var stream,0);
        if(handle==new nint(-1))
        {
            int error=Marshal.GetLastWin32Error();
            if(error==38)return; // ERROR_HANDLE_EOF: no streams on an ordinary directory.
            throw new IOException("Cannot verify project named streams for safe Save: "+path,new Win32Exception(error));
        }
        try
        {
            int count=0;
            do
            {
                if(++count>1024||stream.Name!="::$DATA")
                    throw new IOException("Same-folder Save refuses alternate named streams on "+path+". They were preserved; use Save As for the project data.");
            }while(FindNextStreamW(handle,out stream));
            int error=Marshal.GetLastWin32Error();
            if(error!=38)throw new IOException("Cannot finish verifying project named streams.",new Win32Exception(error));
        }
        finally {_=FindClose(handle);}
    }

    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct StreamData
    {
        public long Size;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=296)] public string Name;
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true,ExactSpelling=true)]
    static extern nint FindFirstStreamW(string fileName,int infoLevel,out StreamData stream,uint flags);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true,ExactSpelling=true)]
    [return:MarshalAs(UnmanagedType.Bool)] static extern bool FindNextStreamW(nint handle,out StreamData stream);
    [DllImport("kernel32.dll",SetLastError=true,ExactSpelling=true)]
    [return:MarshalAs(UnmanagedType.Bool)] static extern bool FindClose(nint handle);
}
