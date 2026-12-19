using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Map = System.Collections.Generic.Dictionary<string, object>;

namespace Pulselet
{
    // No desktop credentials, access tokens or usage details are sent to GitHub.
    internal sealed class Release
    {
        const string Repository="GigiBeridzeAxal/Pulselet";
        const int MaxPackage=16*1024*1024;
        public static readonly Version Current=Assembly.GetExecutingAssembly().GetName().Version;
        public readonly Version Version;
        public readonly string Url, Hash, Name;
        readonly int size;

        Release(Version version, string url, string hash, int size) {
            Version=version; Url=url; Hash=hash; this.size=size;
            Name="Pulselet-"+version.ToString(3)+"-windows-x64";
        }

        internal static Release Parse(Map data,Version current)
        {
            if(data==null || !(data.Field("draft") is false) || !(data.Field("prerelease") is false))
                throw new InvalidDataException("Stable release unavailable");
            var tag=data.Str("tag_name") ?? "";
            if(!Regex.IsMatch(tag,@"\Av\d{1,5}\.\d{1,5}\.\d{1,5}\z") ||
               !Version.TryParse(tag.Substring(1)+".0",out var version) || tag!="v"+version.ToString(3))
                throw new InvalidDataException("Invalid version");
            if(version<=current) return null;
            string file="Pulselet-"+version.ToString(3)+"-windows-x64.zip";
            string expected="https://github.com/"+Repository+"/releases/download/"+tag+"/"+file;
            var asset=(data.Field("assets") as object[] ?? Array.Empty<object>()).OfType<Map>()
                .SingleOrDefault(a=>a.Str("name")==file);
            string digest=asset.Str("digest") ?? "";
            if(asset.Str("state")!="uploaded" || asset.Str("browser_download_url")!=expected ||
               !Regex.IsMatch(digest,@"\Asha256:[0-9a-fA-F]{64}\z") ||
               !(asset.Field("size") is int n) || n<1 || n>MaxPackage)
                throw new InvalidDataException("Package unavailable");
            return new Release(version,expected,digest.Substring(7),n);
        }

        internal static bool Trusted(Uri uri) => uri.IsAbsoluteUri && uri.Scheme=="https" &&
            uri.IsDefaultPort && uri.UserInfo=="" && (uri.Host=="api.github.com" ||
            uri.Host=="github.com" || uri.Host=="release-assets.githubusercontent.com" ||
            uri.Host=="objects.githubusercontent.com");

        static async Task<byte[]> Fetch(string url,int limit,CancellationToken cancel)
        {
            using(var handler=new HttpClientHandler { AllowAutoRedirect=false, UseCookies=false })
            using(var http=new HttpClient(handler))
            using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancel))
            {
                deadline.CancelAfter(TimeSpan.FromSeconds(40));
                http.DefaultRequestHeaders.UserAgent.ParseAdd("Pulselet/"+Current.ToString(3));
                Uri uri=new Uri(url);
                for(int i=0;i<4;i++) {
                    if(!Trusted(uri)) throw new InvalidDataException("Unexpected download host");
                    using(var response=await http.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,deadline.Token).ConfigureAwait(false))
                    {
                        int status=(int)response.StatusCode;
                        if(status>=300 && status<400 && response.Headers.Location!=null) {
                            uri=new Uri(uri,response.Headers.Location);
                            continue;
                        }
                        response.EnsureSuccessStatusCode();
                        if(response.Content.Headers.ContentLength>limit) throw new InvalidDataException("File too large");
                        using(var input=await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using(var output=new MemoryStream())
                        {
                            var b=new byte[32768];
                            int read;
                            while((read=await input.ReadAsync(b,0,b.Length,deadline.Token).ConfigureAwait(false))>0) {
                                if(output.Length+read>limit) throw new InvalidDataException("File too large");
                                output.Write(b,0,read);
                            }
                            return output.ToArray();
                        }
                    }
                }
                throw new InvalidDataException("Unexpected redirects");
            }
        }

        public static async Task<Release> Latest(CancellationToken cancel)
        {
            var body=await Fetch("https://api.github.com/repos/"+Repository+"/releases/latest",1024*1024,cancel).ConfigureAwait(false);
            return Parse(Quota.Json(Encoding.UTF8.GetString(body)),Current);
        }

        internal byte[] Unpack(byte[] package)
        {
            if(package.Length!=size) throw new InvalidDataException("Incomplete package");
            using(var sha=SHA256.Create()) {
                var digest=BitConverter.ToString(sha.ComputeHash(package)).Replace("-","");
                if(!digest.Equals(Hash,StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Checksum mismatch");
            }
            using(var zip=new ZipArchive(new MemoryStream(package),ZipArchiveMode.Read)) {
                // Read only one known file. Archive names are never used as local filesystem paths.
                var entry=zip.Entries.SingleOrDefault(e=>e.FullName.Replace('\\','/')==Name+"/Pulselet.exe");
                if(entry==null || entry.Length<1 || entry.Length>MaxPackage)
                    throw new InvalidDataException("Missing executable");
                var bytes=new byte[(int)entry.Length];
                using(var stream=entry.Open()) {
                    int n;
                    for(int pos=0;pos<bytes.Length;pos+=n) {
                        n=stream.Read(bytes,pos,bytes.Length-pos);
                        if(n==0) throw new InvalidDataException("Truncated executable");
                    }
                    if(stream.ReadByte()!=-1) throw new InvalidDataException("Unexpected executable length");
                }
                return bytes;
            }
        }
        public async Task<byte[]> Download(CancellationToken cancel) =>
            Unpack(await Fetch(Url,size,cancel).ConfigureAwait(false));
    }

    internal sealed class UpdateService : IDisposable
    {
        readonly DispatcherTimer timer=new DispatcherTimer(DispatcherPriority.Background);
        readonly CancellationTokenSource stop=new CancellationTokenSource();
        Release available;
        string note="v"+Release.Current.ToString(3);
        bool installing;
        public bool Busy {get;private set;}
        public bool Available => available!=null;
        public string Title => Busy ? (installing ? "Installing update…" : "Checking for updates…")
            : Available ? "Update to v"+available.Version.ToString(3) : "Check for updates";
        public string Note => note;
        public event Action Changed;
        public event Action Restart;
        public void Start()
        {
            timer.Interval=TimeSpan.FromSeconds(10);
            timer.Tick+=(s,e)=> { timer.Interval=TimeSpan.FromHours(6); Check(); };
            timer.Start();
        }
        public void Click()
        {
            if(Busy) return;
            if(available!=null) Install();
            else Check();
        }
        async void Check()
        {
            if(Busy) return;
            Busy=true;
            note="GitHub";
            Changed?.Invoke();
            try {
                available=await Task.Run(()=>Release.Latest(stop.Token));
                note=Available ? "Install and restart" : "v"+Release.Current.ToString(3)+" · Up to date";
            }
            catch(Exception) { note=Available ? "Retry install" : "Check failed · Retry"; }
            finally { Busy=false; if(!stop.IsCancellationRequested) Changed?.Invoke(); }
        }
        async void Install()
        {
            installing=Busy=true;
            note="Downloading";
            Changed?.Invoke();
            try {
                var release=available;
                byte[] exe=await Task.Run(()=>release.Download(stop.Token));
                stop.Token.ThrowIfCancellationRequested();
                note="Restarting";
                Changed?.Invoke();
                await Task.Run(()=>Installer.Stage(exe,release.Version));
                Restart?.Invoke();
            }
            catch(Exception) {
                installing=Busy=false;
                note="Failed · Retry";
                if(!stop.IsCancellationRequested) Changed?.Invoke();
            }
        }
        public void Dispose() {timer.Stop();stop.Cancel();}
    }

    // Both processes run as the signed-in user. The verified new executable handles the
    // handoff, leaving the old file in place until the original process has finished.
    internal static class Installer
    {
        static readonly string Home=AppDomain.CurrentDomain.BaseDirectory;
        static readonly string Target=Path.Combine(Home,"Pulselet.exe");
        static string StagePath(string id)=>Path.Combine(Home,"Pulselet.update."+id+".exe");
        static string Signal(string id)=>@"Local\Pulselet.Install."+id;
        static bool Same(string a,string b)=>string.Equals(a,b,StringComparison.OrdinalIgnoreCase);
        static Process Launch(string path,string args)=>Process.Start(new ProcessStartInfo(path,args)
            { WorkingDirectory=Home, UseShellExecute=false, CreateNoWindow=true });

        static void Delete(string path)
        {
            try {File.Delete(path);} catch(IOException){} catch(UnauthorizedAccessException){}
        }

        public static void Stage(byte[] exe,Version version)
        {
            if(!Same(Assembly.GetExecutingAssembly().Location,Target) || version<=Release.Current)
                throw new InvalidOperationException("Unexpected install path or version");
            string id=Guid.NewGuid().ToString("N"), staged=StagePath(id);
            try {
                using(var file=new FileStream(staged,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    file.Write(exe,0,exe.Length);
                using(var file=new FileStream(staged,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                    var metadata=AssemblyName.GetAssemblyName(staged);
                    if(metadata.Name!="Pulselet" || metadata.Version!=version) throw new InvalidDataException("Wrong binary");
                    using(var ready=new EventWaitHandle(false,EventResetMode.AutoReset,Signal(id)))
                    using(var helper=Launch(staged,"--apply-update "+Process.GetCurrentProcess().Id))
                    {
                        if(!ready.WaitOne(15000)) throw new TimeoutException("Update helper did not start");
                    }
                }
            } catch { Delete(staged); throw; }
        }

        public static void Apply(string parentId)
        {
            var self=Assembly.GetExecutingAssembly().Location;
            var match=Regex.Match(Path.GetFileName(self),@"\APulselet\.update\.([a-f0-9]{32})\.exe\z");
            if(!match.Success || !int.TryParse(parentId,out int pid)) return;
            string id=match.Groups[1].Value, next=self+".ready", backup=self+".previous";
            bool replaced=false, handedOff=false;
            try {
                using(var parent=Process.GetProcessById(pid))
                using(var ready=EventWaitHandle.OpenExisting(Signal(id))) {
                    if(!Same(parent.MainModule.FileName,Target) || AssemblyName.GetAssemblyName(Target).Version>=Release.Current) return;
                    ready.Set();
                    if(!parent.WaitForExit(25000)) return;
                    handedOff=true;
                }
                File.Copy(self,next,false);
                File.Replace(next,Target,backup);
                replaced=true;
                using(var started=new EventWaitHandle(false,EventResetMode.AutoReset,Signal(id)+".Ready"))
                using(var child=Launch(Target,"--updated "+id)) {
                    for(int i=0;i<120;i++) {
                        if(started.WaitOne(250)) {Delete(backup); return;}
                        if(child.HasExited) throw new InvalidOperationException("Update did not open");
                    }
                    // Never terminate an application that is still starting.
                    if(child.HasExited) throw new InvalidOperationException("Update did not open");
                }
            } catch(Exception) {
                if(!handedOff) return;
                try {
                    if(replaced && File.Exists(backup)) File.Replace(backup,Target,null);
                    if(File.Exists(Target)) Launch(Target,"").Dispose();
                } catch(Exception) {}
                MessageBox.Show("The update could not finish. Check that the Pulselet folder is writable, then try again.","Pulselet");
            } finally { Delete(next); }
        }

        public static void Confirm(string id)
        {
            if(!Guid.TryParseExact(id,"N",out _) || !Same(Assembly.GetExecutingAssembly().Location,Target)) return;
            try {
                using(var started=EventWaitHandle.OpenExisting(Signal(id)+".Ready")) started.Set();
            } catch(WaitHandleCannotBeOpenedException) { return; }
            Task.Run(async ()=>{
                var helper=StagePath(id);
                for(int i=0;i<25 && File.Exists(helper);i++) {await Task.Delay(300);Delete(helper);}
            });
        }
    }
}
