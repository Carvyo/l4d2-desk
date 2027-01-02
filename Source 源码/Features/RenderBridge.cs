using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32.SafeHandles;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    // This transaction is deliberately separate from the MOD journal. Only the known
    // Steam renderer can be borrowed, and only for the lifetime of an offline session.
    internal sealed class RenderBridge
    {
#if VERIFICATION
        // Offline fixtures never carry Valve binaries or a valid product fingerprint.
        internal static readonly string Stock=Hash(Encoding.ASCII.GetBytes("DESK STOCK"));
#else
        internal const string Stock="7BF7C95D81FF33B951FF985037401FF5A792474F1E3B9C5D2F521AFFB92B9073";
#endif
        const string Client="DeskRender.x86",Host="DeskRender.x64",Probe="DeskRender.test";
        static readonly byte[] Salt=Encoding.UTF8.GetBytes("L4D2Desk.Render.v1");
        internal readonly string Root,Bin,Folder,Engine,Executable,StockPath,HostPath;
        readonly string ticket,staging,retired;
        internal string VulkanPath=>Path.Combine(Folder,VulkanPackage.Runtime);
        internal RenderBridge(string path)
        {
            Root=Path.GetFullPath(path).TrimEnd('\\');
            Assert(DeskIndex.Game(Root),Ui.T("未找到本机游戏。"));
            Bin=Path.Combine(Root,"bin");
            Folder=Path.Combine(Bin,"DeskRender");
            Engine=Path.Combine(Bin,"dxvk_d3d9.dll");
            Executable=Path.Combine(Root,"left4dead2.exe");
            StockPath=Path.Combine(Folder,"original.bin");
            HostPath=Path.Combine(Folder,"DeskRender64.exe");
            ticket=Path.Combine(Folder,"session.dat");
            staging=Path.Combine(Folder,"staged.bin");
            retired=Path.Combine(Folder,"retired.bin");
        }
        internal bool Pending { get { return Exists(Folder); } }
        internal static bool InUse(string name)
        {
            var group=Process.GetProcessesByName(name);
            foreach(var p in group)p.Dispose();
            return group.Length>0;
        }
        internal static bool Busy => InUse("left4dead2")||InUse("DeskRender64")||InUse("srcds")||InUse("JSGME");
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode,SetLastError=true)]
        static extern bool CreateDirectoryW(string path,IntPtr security);
        internal static void Make(string path)
        {
            Dir(Path.GetDirectoryName(path));
            Assert(CreateDirectoryW(path,IntPtr.Zero),Ui.T("无法新建专用目录。已有内容将保留，请查看 ")+path);
            Dir(path);
        }
        static byte[] Payload(string key)
        {
            using(var resource=Assembly.GetExecutingAssembly().GetManifestResourceStream(key))
            {
                Assert(resource!=null && resource.Length>1024 && resource.Length<16*1024*1024,Ui.T("缺少内置渲染组件，请使用完整发布版。"));
                using(var ms=new MemoryStream()){resource.CopyTo(ms);return ms.ToArray();}
            }
        }
        internal static void Put(string p,byte[] raw)
        {
            Dir(Path.GetDirectoryName(p));
            using(var fs=new FileStream(p,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {fs.Write(raw,0,raw.Length);fs.Flush(true);}
            Expect(p,Hash(raw));
        }
        internal static void RemoveOwned(string path,string sum)
        {
            if(!Exists(path))return;
            Expect(path,sum);File.Delete(path);
        }
        internal static bool Matches(string path,string hash)
        {
            return Exists(path) && new FileInfo(path).Length<16*1024*1024 && Hash(path)==hash;
        }
        internal string Check()
        {
            Dir(Root);
            if(!Exists(Bin))return Ui.T("当前目录缺少 bin 文件夹");
            Dir(Bin);
            if(Pending){ReadTicket();return Ui.T("上次渲染组件尚未还原");}
            if(CrowdPool.Occupied(Root))return CrowdPool.Conflict;
            if(!Matches(Engine,Stock))return Ui.T("原版渲染文件缺失、版本不符或已有第三方组件");
            if(!Matches(Executable,GameStack.Original))return Ui.T("当前游戏版本尚未适配");
            if(Exists(Path.Combine(Root,"d3d9.dll"))||Exists(Path.Combine(Bin,"d3d9.dll")))
                return Ui.T("检测到其他 D3D9 组件，暂不混用");
            return "";
        }
        internal MaterialMount Deploy(byte[] vk=null,HordeFiles lab=null,bool stock=false,CrowdPool pool=null,GameStack stack=null,bool materials=false,MapStart mapStart=null)
        {
            Journal.Guard(Root);
            var problem=Check();Assert(problem=="",problem);
            Assert(!InUse("DeskRender64"),Ui.T("渲染进程仍在运行。"));
            Assert(!stock||vk==null,Ui.T("原版对照不加载 Vulkan 桥。"));
            Assert(pool==null||Library.Ignore.Equals(pool.Root,Root),Ui.T("骨骼池文件与游戏目录不匹配。"));
            Assert(stack==null||(pool!=null&&Library.Ignore.Equals(stack.Root,Root)),Ui.T("线程栈与骨骼池不属于同一游戏目录。"));
            Assert(lab?.Plan.Dense!=true||pool!=null,Ui.T("大尸潮档位需要先启用大尸潮增强。"));
            Assert(!materials||!stock,Ui.T("原版对照不加载临时材质包。"));
            Assert(mapStart==null||(lab==null&&Library.Ignore.Equals(mapStart.Root,Root)),Ui.T("启动参数不正确。"));
            var mount=materials?MaterialMount.Prepare(Root):null;
            var client=Payload(Client);var host=Payload(Host);
            string record=string.Join("\n",Root,Stock,Hash(client),Hash(host));
            if(vk!=null)record+="\n"+Hash(vk);
            if(lab!=null)record+="\n"+lab.Ticket;
            if(pool!=null)record+="\n"+pool.Ticket;
            if(stack!=null)record+="\n"+stack.Ticket;
            if(mount!=null)record+="\n"+mount.Ticket;
            if(mapStart!=null)record+="\n"+mapStart.Ticket;
            var note=ProtectedData.Protect(Encoding.UTF8.GetBytes(record),Salt,DataProtectionScope.CurrentUser);
            Make(Folder);
            try
            {
                Put(ticket,note);
                pool?.Install();
                stack?.Install();
                // Keep the high-density script unavailable until we see the requested
                // client module loaded in the new game process. Never start it blind.
                // The game can create ems itself during startup. Prepare missing
                // directories while still under the launch lock, never the dense script.
                if(lab?.Plan.Dense==true)lab.PrepareFolders();
                else lab?.Install();
                mapStart?.Install();
                if(stock)return null;
                mount?.Install();
                Put(HostPath,host);Put(staging,client);
                if(vk!=null)Put(VulkanPath,vk);
                Journal.Guard(Root);Dir(Folder);Expect(Engine,Stock);Expect(StockPath,"-");
                Expect(staging,Hash(client));Expect(HostPath,Hash(host));
                File.Replace(staging,Engine,StockPath);
                Expect(StockPath,Stock);Expect(Engine,Hash(client));
                return mount;
            }
            catch
            {
                // If the original has moved, the same checked recovery path handles both
                // normal and interrupted launches. Never remove an unknown file.
                if(Exists(ticket)&&Hash(ticket)==Hash(note))Restore();
                else if(!Directory.EnumerateFileSystemEntries(Folder).Any())Directory.Delete(Folder);
                throw;
            }
        }
        string[] ReadTicket()=>ReadTicket(out _,out _,out _,out _,out _);
        internal HordeFiles Lab(){CrowdPool pool;return Lab(out pool);}
        internal HordeFiles Lab(out CrowdPool pool){GameStack stack;return Lab(out pool,out stack);}
        internal HordeFiles Lab(out CrowdPool pool,out GameStack stack)
        {
            return Lab(out pool,out stack,out _);
        }
        internal HordeFiles Lab(out CrowdPool pool,out GameStack stack,out MaterialMount mount)
            =>Lab(out pool,out stack,out mount,out _);
        internal HordeFiles Lab(out CrowdPool pool,out GameStack stack,out MaterialMount mount,out MapStart mapStart)
        {
            pool=null;stack=null;mount=null;mapStart=null;
            HordeFiles lab;
            if(!Pending||!Exists(ticket))return null;
            ReadTicket(out lab,out pool,out stack,out mount,out mapStart);return lab;
        }
        string[] ReadTicket(out HordeFiles lab,out CrowdPool pool,out GameStack stack,out MaterialMount mount,out MapStart mapStart)
        {
            lab=null;pool=null;stack=null;mount=null;mapStart=null;
            Dir(Root);Dir(Bin);Dir(Folder);
            Assert(Exists(ticket),Ui.T("bin\\DeskRender 已有其他文件，未改动。"));
            var fields=Encoding.UTF8.GetString(ProtectedData.Unprotect(Read(ticket,4096),Salt,DataProtectionScope.CurrentUser)).Split('\n');
            if(fields.Length>=5&&fields.Last().StartsWith("MAP1|",StringComparison.Ordinal))
            {
                mapStart=MapStart.Decode(Root,fields.Last());
                fields=fields.Take(fields.Length-1).ToArray();
            }
            if(fields.Length>=5&&fields.Last().StartsWith("MAT1|",StringComparison.Ordinal))
            {
                mount=MaterialMount.Decode(Root,fields.Last());
                fields=fields.Take(fields.Length-1).ToArray();
            }
            if(fields.Length>=6&&fields.Last().StartsWith("STACK1|",StringComparison.Ordinal))
            {
                stack=GameStack.Decode(Root,fields.Last());
                fields=fields.Take(fields.Length-1).ToArray();
            }
            if(fields.Length>=5&&fields.Last().StartsWith("POOL1|",StringComparison.Ordinal))
            {
                pool=CrowdPool.Decode(Root,fields.Last());
                fields=fields.Take(fields.Length-1).ToArray();
            }
            if(fields.Length>=5&&fields.Last().StartsWith("LAB1|",StringComparison.Ordinal))
            {
                lab=HordeFiles.Decode(Root,fields.Last());
                fields=fields.Take(fields.Length-1).ToArray();
            }
            Assert(stack==null||pool!=null,Ui.T("缺少同局骨骼池记录，未改动游戏。"));
            Assert(mapStart==null||lab==null,Ui.T("启动参数不正确。"));
            Assert((fields.Length==4||fields.Length==5) && Library.Ignore.Equals(fields[0],Root) && fields[1]==Stock &&
                fields.Skip(2).All(h=>Regex.IsMatch(h,@"\A[A-F0-9]{64}\z")),Ui.T("渲染记录与当前目录不匹配。请保留原件，勿覆盖。"));
            return fields;
        }
        internal void Restore()
        {
            Journal.Guard(Root);
            Assert(!InUse("DeskRender64"),Ui.T("渲染进程仍在退出，请稍后重试。"));
            if(!Pending)return;
            var row=ReadTicket(out var lab,out var pool,out var stack,out var mount,out var mapStart);var markerHash=Hash(ticket);
            // Restore the launcher first. A conflict in one component should not prevent recovery of the others.
            // Retain the protected ticket for a second pass after any conflict.
            Exception poolError=null,stackError=null,materialError=null,mapError=null;
            try{stack?.Restore();}catch(Exception e){stackError=e;}
            try{pool?.Clean();}catch(Exception e){poolError=e;}
            try{mount?.Restore();}catch(Exception e){materialError=e;}
            try{mapStart?.Restore();}catch(Exception e){mapError=e;}
            string actual=Optional(Engine);
            if(actual==row[2])
            {
                Expect(StockPath,Stock);Expect(retired,"-");Expect(Engine,row[2]);
                File.Replace(StockPath,Engine,retired);
            }
            else if(actual=="-" && Matches(StockPath,Stock))File.Move(StockPath,Engine);
            else Assert(actual==Stock,Ui.T("游戏文件已被外部修改，未覆盖。原件保留在 ")+StockPath);
            Expect(Engine,Stock);
            RemoveOwned(StockPath,Stock);
            RemoveOwned(staging,row[2]);RemoveOwned(retired,row[2]);RemoveOwned(HostPath,row[3]);
            if(row.Length==5)RemoveOwned(VulkanPath,row[4]);
            foreach(var name in new[]{"host.log","client.log"})
            {
                var path=Path.Combine(Folder,name);if(!Exists(path))continue;
                Regular(path);
                using(var f=File.OpenRead(path))
                using(var reader=new BinaryReader(f))
                {
                    string first=Encoding.ASCII.GetString(reader.ReadBytes(112));
                    Assert(f.Length==0 || Regex.IsMatch(first,@"^\d\d:\d\d:\d\d\.\d\d\d "+(name=="host.log"?"x64 D3D9 protocol=":"Desk bridge x86 protocol=")),
                           Ui.T("日志与本次渲染不符，已保留。"));
                }
                File.Delete(path);
            }
            if(lab!=null)lab.Clean();
            if(mapError!=null)throw new IOException(Ui.T("选图临时文件已变化。请保留原件，检查后再还原。"),mapError);
            if(materialError!=null)throw new IOException(Ui.T("临时材质包或模组清单已变化，未覆盖。请检查后再次还原。"),materialError);
            if(stackError!=null)throw new IOException(GameStack.Conflict,stackError);
            if(poolError!=null)throw new IOException(Ui.T("请检查骨骼池临时文件，已保留还原记录。"),poolError);
            Assert(!Directory.EnumerateFileSystemEntries(Folder).Any(p=>!Library.Ignore.Equals(p,ticket)),
                Ui.T("已还原原版。渲染目录中仍有其他文件，请检查 ")+Folder);
            RemoveOwned(ticket,markerHash);
            Directory.Delete(Folder);
        }
        // Check only names enabled before starting. The game can add local VPKs,
        // reorder entries or rewrite the file while the Workshop is mounting.
        // Never open a path taken from the list or write a stale copy back.
        internal static string[] EnabledWorkshop(string root)
        {
            try
            {
                var path=Target(root,Checklist);
                if(!Exists(path))return Array.Empty<string>();
                return AddonListEditor.Read(Read(path)).Where(x=>x.Value&&
                    x.Key.StartsWith("workshop/",StringComparison.OrdinalIgnoreCase)).Select(x=>x.Key).ToArray();
            }
            catch(Exception){return null;}
        }
        internal static bool WorkshopGap(string[] before,string root)
        {
            if(before==null)return true;
            if(before.Length==0)return false;
            var after=EnabledWorkshop(root);
            return after==null||before.Except(after,StringComparer.OrdinalIgnoreCase).Any();
        }
        internal const int StatsIncomplete=11;
        internal const int RenderWarnings=12;
        internal const int DumpFound=14;
        // Live sampling can fall back to the previous complete row. At exit,
        // both final rows must belong to the same renderer. Only merge the
        // host's last error count after validating the entire pair.
        internal static FrameTotals FinalTotals(string client,string host,bool vulkan,Flight flight=null)
        {
            if(string.IsNullOrEmpty(client)||string.IsNullOrEmpty(host)||
               client.Contains("writer dropped=")||host.Contains("writer dropped=")||
               client.Contains("!incomplete!")||host.Contains("!incomplete!"))return null;
            const string time=@"(?:[01][0-9]|2[0-3]):[0-5][0-9]:[0-5][0-9]\.[0-9]{3} ";
            const string ok=time+@"writer ok host=(?<pid>[1-9][0-9]{0,9})\r?\n";
            const string number=@"(?<count>[0-9]{1,20})";
            var report=Regex.Match(host,@"(?m)^"+time+"api="+(vulkan?"Vulkan":"D3D9")+
                @" frames=(?<frames>[1-9][0-9]{0,19}) draws="+number+" calls="+number+" batches="+number+
                " live="+number+" created="+number+" upload="+number+" readback="+number+" active="+number+
                " peak="+number+" privateMiB="+number+@" errors=(?<errors>[0-9]{1,20})\r?\n"+ok+time+@"closed\r?\n\z");
            if(!report.Success)return null;
            var row=Regex.Match(client,@"(?m)^(?<sample>"+time+@"session [^\r\n]{1,512}\r?\n)"+ok+@"\z");
            if(!row.Success||row.Groups["pid"].Value!=report.Groups["pid"].Value)return null;
            var culture=CultureInfo.InvariantCulture;
            uint pid;
            ulong presents,value;
            long errors;
            if(!uint.TryParse(report.Groups["pid"].Value,NumberStyles.None,culture,out pid)||pid==0||
               !ulong.TryParse(report.Groups["frames"].Value,NumberStyles.None,culture,out presents)||
               !long.TryParse(report.Groups["errors"].Value,NumberStyles.None,culture,out errors))return null;
            foreach(Capture field in report.Groups["count"].Captures)
                if(!ulong.TryParse(field.Value,NumberStyles.None,culture,out value))return null;
            var total=FrameTotals.Parse(row.Groups["sample"].Value);
            // The first successful Present, and the first one after each reset,
            // establish a timestamp without generating a client frame interval.
            if(total==null||presents<=(ulong)total.Frames)return null;
            if(flight!=null)flight.Errors=Math.Max(flight.Errors,errors);
            return total;
        }
        internal static int FinalResult(int result,Flight flight,bool logged)
        {
            // A dump can also be written for a handled exception. Never turn
            // a zero game exit into a crash on the strength of a dump alone.
            if((result==0||result==4)&&flight.Exit==0&&flight.Evidence?.Dump!=null)return DumpFound;
            if(result!=0)return result;
            if(flight.ScriptFailure!=0)return ScriptFailed;
            if(!logged)return 6;
            if(flight.WorkshopGap)return 10;
            if(flight.ScriptIncomplete)return 7;
            if(flight.StatsIncomplete)return StatsIncomplete;
            if(flight.Incomplete)return 7;
            return flight.Errors>0?RenderWarnings:0;
        }
        internal static readonly System.Collections.ObjectModel.ReadOnlyCollection<int> FrameLimits=
            Array.AsReadOnly(new[]{0,60,90,120,144,165});
        internal static string LimitArgument(int limit)
        {
            Assert(FrameLimits.Contains(limit),Ui.T("帧率上限不在可选范围内。"));
            return limit==0?"":" --fps="+limit.ToString(CultureInfo.InvariantCulture);
        }
        internal static int ReadLimit(ref string[] args)
        {
            if(args.Length<5||!args.Last().StartsWith("--fps=",StringComparison.Ordinal))return 0;
            foreach(int rate in FrameLimits)
            {
                if(rate==0||LimitArgument(rate).Substring(1)!=args.Last())continue;
                args=args.Take(args.Length-1).ToArray();
                return rate;
            }
            throw new InvalidDataException(Ui.T("帧率上限不在可选范围内。"));
        }
        static string HotelWait(int rate)
        {
            // Keep the timing of the legacy hotel benchmark independent
            // of the ordinary user-selected map path.
            if(rate==0)return " +wait 9000";
            string step=" +wait "+(rate*20).ToString(CultureInfo.InvariantCulture);
            return step+step;
        }
        internal static string Arguments(bool hotel,bool vulkan=false,bool quick=false,int limit=0,LaunchMap map=null,MapStart mapStart=null)
        {
            Assert(map==null||(!hotel&&!quick),Ui.T("启动参数不正确。"));
            Assert(mapStart==null||map!=null,Ui.T("启动参数不正确。"));
            Assert(!quick||hotel,Ui.T("快测只支持本地旅馆地图。"));
            // This is an explicit, fixed in-engine run. Never send a close signal
            // from the manager or pass through arbitrary commands or config files.
            Assert(FrameLimits.Contains(limit),Ui.T("帧率上限不在可选范围内。"));
            return "-insecure -windowed -vulkan -novid"+(vulkan?" -desk-vulkan":"")+
                (limit>0?" +fps_max "+limit.ToString(CultureInfo.InvariantCulture):"")+
                (hotel?" +sv_lan 1"+HotelWait(limit)+" +map c1m1_hotel":
                    map!=null?" +sv_lan 1 +"+(mapStart?.Command(map)??map.Command):"")+
                (quick?HotelWait(limit)+" +quit":"");
        }
        // A separate copy of the manager acts as a session guardian. It outlives the WPF window.
        internal static FileStream Pin(string path,byte[] expected)
        {
            if(expected==null)return null;
            Regular(path);
            var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
            try
            {
                Expect(path,Hash(expected));return file;
            }
            catch{file.Dispose();throw;}
        }
        internal static string BuildArgs(bool hotel,bool vulkan,bool quick,bool stock,HordeFiles lab,bool crowd=false,bool texture=false,int limit=0,bool warmup=false,LaunchMap map=null,MapStart mapStart=null)
        {
            Assert(!warmup||(!stock&&!vulkan&&!texture),Ui.T("场景预热仅支持 64 位 D3D9，请先关闭高清纹理按需加载。"));
            Assert(!stock||(!vulkan&&!texture),Ui.T("原版对照不能选用外置渲染或按需加载。"));
            Assert(lab==null||(!quick&&!hotel&&map==null),Ui.T("脚本模式使用独立的起点。"));
            Assert(lab==null||limit==0,Ui.T("尸潮脚本使用固定的 120 FPS 上限。"));
            var args=Arguments(hotel,vulkan,quick,limit,map,mapStart);
            if(stock)args=args.Replace(" -vulkan","");
            if(texture)args=args.Replace(" -novid"," -novid -desk-hd");
            if(warmup)args=args.Replace(" -novid"," -novid -desk-warmup");
            if(crowd&&!hotel&&map==null&&lab==null)args+=" +sv_lan 1";
            if(lab!=null)args+=" +fps_max 120"+lab.Plan.Commands(lab.Id);
            return args;
        }
        internal int Run(bool hotel,string archive=null,bool quick=false,bool stock=false,HordePlan plan=null,bool crowd=false,bool expandStack=false,bool texture=false,int limit=0,bool warmup=false,bool materials=false,string mapKey=null)
        {
            Assert(mapKey==null||(!hotel&&!quick&&plan==null&&LaunchMap.IsKey(mapKey)),Ui.T("启动参数不正确。"));
            Assert(!warmup||(!stock&&archive==null&&!texture),Ui.T("场景预热仅支持 64 位 D3D9，请先关闭高清纹理按需加载。"));
            Assert(FrameLimits.Contains(limit)&&(limit==0||plan==null),Ui.T("启动参数不正确。"));
            Assert(Library.Ignore.Equals(Root,DeskIndex.Locate()),Ui.T("请使用 Steam 登记的游戏目录。"));
            Assert(InUse("steam"),Ui.T("请先打开 Steam 并登录。"));
            Assert(!stock||(archive==null&&!texture),Ui.T("原版对照不加载外部渲染或按需纹理。"));
            if(plan!=null)Assert(plan.Start.Available(Root),Ui.T("无法核对「")+plan.Start.Title+Ui.T("」地图，请先在 Steam 检查本地文件。"));
            var vk=archive==null?null:VulkanPackage.Load(archive);
            if(vk!=null)ProbeVulkan(Root,vk);
            int result=0;
            var record=new RenderRun {Vulkan=vk!=null,Scene=quick?3:hotel||mapKey!=null?1:0,RequestedLimit=limit,Warmup=warmup};
            crowd=crowd||expandStack||plan?.Dense==true;
            var flight=new Flight {Backend=stock?0:vk!=null?2:1,Scene=record.Scene,Plan=plan,Pool=crowd?1:0,Stack=expandStack?1:0};
            if(texture){flight.Texture.Mode=1;record.Texture.Mode=1;}
            FlightBook book=null;
            var logged=false;
            Journal.Exclusive(Root,()=>{
                Journal.HeadId(Root);
                var selected=mapKey==null?null:LaunchMap.Resolve(Root,mapKey);
                record.StartMap=selected?.Id??(hotel&&!quick?"c1m1_hotel":"");
                var workshop=hotel||selected!=null||plan!=null?EnabledWorkshop(Root):Array.Empty<string>();
                var mapStart=MapStart.Prepare(Root,selected,limit,workshop);
                var lab=plan==null?null:HordeFiles.Prepare(Root,plan);
                var pool=crowd?CrowdPool.Prepare(Root):null;
                var stack=expandStack?new GameStack(Root):null;
                string args=BuildArgs(hotel,vk!=null,quick,stock,lab,crowd,texture,limit,warmup,selected,mapStart);
                bool deployed=!stock||lab!=null||pool!=null||mapStart!=null;
                MaterialMount mount=null;
                if(deployed)mount=Deploy(vk,lab,stock,pool,stack,materials,mapStart);
                else {string problem=Check();Assert(problem=="",problem);}
                bool exited=false;
                var late=lab?.Plan.Dense==true?new DeferredHorde(lab.Install,()=>Pin(lab.Script,lab.Plan.Script(lab.Id))):null;
                int code=-1;
                try
                {
                    if(stock)Expect(Engine,Stock);
                    else {Expect(Engine,Hash(Payload(Client)));Expect(HostPath,Hash(Payload(Host)));}
                    if(lab!=null&&late==null)Expect(lab.Script,lab.HashValue);
                    var start=new ProcessStartInfo(Executable,args){UseShellExecute=false,WorkingDirectory=Root};
                    using(var locked=Pin(VulkanPath,vk))
                    using(var pinnedMaterials=mount?.Pin())
                    using(var pinnedOriginal=stack?.PinBackup())
                    using(var pinnedLauncher=stack?.Pin())
                    using(var pinnedClient=pool?.Pin())
                    using(var script=lab==null||late!=null?null:Pin(lab.Script,lab.Plan.Script(lab.Id)))
                    using(var pinnedMap=mapStart?.Pin())
                    using(var p=Process.Start(start))
                    {
                        Assert(p!=null,Ui.T("游戏没有启动。"));
                        flight.Pid=p.Id;flight.Start=flight.End=DateTime.UtcNow;
                        try{book=new FlightBook(Root);}catch(Exception){}
                        var clock=Stopwatch.StartNew();long next=0,nextSample=975;
                        while(!p.WaitForExit(mapStart?.State==MapStart.Phase.Waiting?250:975))
                        {
                            if(mapStart?.State==MapStart.Phase.Waiting)
                            {
                                mapStart.Advance(clock.ElapsedMilliseconds);
                                if(clock.ElapsedMilliseconds<nextSample)continue;
                                nextSample=clock.ElapsedMilliseconds+975;
                            }
                            bool ready=false;
                            try
                            {
                                var sample=RenderSample.Read(this);
                                if(sample.Game==p.Id)
                                {
                                    ready=sample.Pool==2&&(stack==null||sample.Stack==2);
                                    record.Observe(sample);
                                    flight.Observe(sample,DateTime.UtcNow);
                                }
                            }
                            catch(Exception){ /* Sampling never cancels the wait or restores live files. */ }
                            if(late!=null)
                            {
                                late.Advance(ready);
                                if(late.Failure!=flight.ScriptFailure)next=0; // publish the fault in this checkpoint
                                flight.ScriptFailure=late.Failure;
                            }
                            if(clock.ElapsedMilliseconds>=next)
                            {
                                next=clock.ElapsedMilliseconds+5000;
                                try{book?.Checkpoint(flight);}catch(Exception){}
                            }
                        }
                        record.End=DateTime.UtcNow;exited=true;code=p.ExitCode;
                        flight.WorkshopGap=(mapStart!=null&&mapStart.State!=MapStart.Phase.Ready)||WorkshopGap(workshop,Root);
                        record.Materials=mount?.Report()??"";
                        if(late!=null)
                        {
                            late.Finish();
                            flight.ScriptFailure=late.Failure;
                            if(late.Failure!=0)WriteWorkerError(late.Diagnostic);
                        }
                        if(code!=0)result=3;
                        else if(flight.ScriptFailure!=0)result=ScriptFailed;
                        else if((crowd&&flight.Pool!=2)||(expandStack&&flight.Stack!=2))result=8;
                    }
                }
                finally
                {
                    late?.Dispose();
                    for(int i=0;i<120&&(InUse("left4dead2")||InUse("DeskRender64"));i++)Thread.Sleep(150);
                    bool restored=false,statsComplete=true;
                    string host=null,client=null;
                    try
                    {
                        // The render child drains pending telemetry before closing.
                        if(exited&&!stock)
                        {
                            // Either side may have failed before the other opened its log.
                            try{host=Tail(Path.Combine(Folder,"host.log"));}catch(Exception){}
                            try{client=Tail(Path.Combine(Folder,"client.log"));}catch(Exception){}
                            try{if(host!=null&&client!=null)record.Total=FinalTotals(client,host,record.Vulkan,flight);}
                            catch(Exception){ /* Missing evidence never blocks restoration. */ }
                        }
                        if(result==0&&!stock)
                        {
                            if(host==null||!Regex.IsMatch(host,@"\bframes=[1-9][0-9]*\b"))result=4;
                            statsComplete=record.Total!=null;
                        }
                        try
                        {
                            if(lab!=null&&exited)flight.Observe(null,record.End,lab.Pulse());
                            if(texture&&host!=null)
                            {
                                var last=TextureStatus.Parse(host);
                                flight.Texture.Merge(last);record.Texture.Merge(last);
                            }
                        }
                        catch(Exception){ /* Restoration has priority. */ }
                        if(deployed)Restore();
                        restored=true;
                        if(result==0&&pool!=null&&!Matches(pool.Original,CrowdPool.Stock))result=9;
                    }
                    finally
                    {
                        if(exited)
                        {
                            flight.Seal(code,record.End,restored,statsComplete);
                            logged=RecordExit(Root,book,flight,client,host,result==4||!statsComplete);
                        }
                    }
                }
            });
            // The flight retains faults, even when a comparison would be misleading.
            if(result==0&&!stock&&plan==null&&flight.CanCompare&&record.Total!=null)
            {
                try{RenderRuns.Add(Root,record);}
                catch(Exception){return 5;}
            }
            if(result==3||result==4||flight.Evidence!=null)
            {
                var e=flight.Evidence??new ExitEvidence();
                string brief=e.Dump!=null?e.Dump.Cause+" · "+e.Dump.Location:
                    e.Fault!=ExitEvidence.Link.None?e.Renderer:result==4?Ui.T("请检查窗口模式和本机显卡。"):
                    e.Title(flight)+" · "+ExitEvidence.Hex(unchecked((uint)flight.Exit));
                WriteWorkerError(brief+(logged?Ui.T("  详情见「稳定性记录」。"):Ui.T("  诊断未完整保存，请检查数据目录。")));
            }
            return FinalResult(result,flight,logged);
        }
        // Run only after the restoration attempt. Either log may be missing.
        // Diagnostic I/O must not change the result or block saving the exit code.
        internal static bool RecordExit(string root,FlightBook book,Flight flight,string client,string host,bool incomplete)
        {
            var evidence=new ExitEvidence();
            try{evidence.Dump=CrashStamp.AtExit(CrashStamp.ReadSince(root,flight.Start),flight);}
            catch(Exception){ /* Missing, damaged or inaccessible dump. */ }
            if(flight.Backend!=0&&(flight.Exit!=0||evidence.Dump!=null||incomplete||flight.Errors>0))
                try{evidence.Inspect(client,host);}catch(Exception){}
            flight.Evidence=evidence.Present?evidence:null;
            try{return book!=null&&book.Finish(flight);}catch(Exception){return false;}
        }
        internal const int ScriptFailed=13;
        static void WriteWorkerError(string message)
        {
            try{Console.Error.WriteLine("\n"+ErrorTag+Convert.ToBase64String(Encoding.UTF8.GetBytes(message)));}
            catch(IOException){}
        }
        const string ErrorTag="L4D2Desk.Worker/1 ";
        // stderr is inherited by the game and potentially by a longer-lived
        // descendant. Only the guardian's exit controls the session lifetime.
        sealed class WorkerLog
        {
            const int Limit=16384;
            readonly StringBuilder line=new StringBuilder();
            bool overflow;
            internal string Diagnostic {get;private set;}="";
            internal void Accept(char c)
            {
                if(c!='\n' && c!='\r')
                {
                    if(line.Length<Limit)line.Append(c);else overflow=true;
                    return;
                }
                if(!overflow && line.Length>ErrorTag.Length)
                {
                    string text=line.ToString();
                    if(text.StartsWith(ErrorTag,StringComparison.Ordinal))
                    {
                        try
                        {
                            var raw=Convert.FromBase64String(text.Substring(ErrorTag.Length));
                            if(raw.Length>0)Diagnostic=new UTF8Encoding(false,true).GetString(raw);
                        }
                        catch(FormatException){}
                        catch(DecoderFallbackException){}
                    }
                }
                overflow=false;line.Clear();
            }
        }
#if VERIFICATION
        internal static string ReadWorkerError(TextReader reader)
        {
            var log=new WorkerLog();
            for(int c;(c=reader.Read())>=0;)log.Accept((char)c);
            log.Accept('\n');
            return log.Diagnostic;
        }
#endif
        [DllImport("kernel32.dll",ExactSpelling=true)]
        static extern bool PeekNamedPipe(SafeFileHandle pipe,IntPtr data,uint capacity,IntPtr read,out uint available,IntPtr remaining);
        [DllImport("kernel32.dll",ExactSpelling=true)]
        static extern bool ReadFile(SafeFileHandle pipe,[Out]byte[] data,uint count,out uint read,IntPtr overlapped);
        sealed class ProbeExitPending : TimeoutException
        {
            internal ProbeExitPending(string folder):base(Ui.T("渲染自检仍在退出，已保留临时目录 ")+folder){}
        }
        static bool StopTimedOutProbe(Process probe)
        {
            try
            {
                if(probe.HasExited)return true;
                try{probe.Kill();}
                catch(Exception ex) when(ex is InvalidOperationException||ex is System.ComponentModel.Win32Exception)
                {
                    if(probe.HasExited)return true; // it may have exited during Kill
                }
                return probe.WaitForExit(3000)||probe.HasExited;
            }
            catch(Exception ex) when(ex is InvalidOperationException||ex is System.ComponentModel.Win32Exception)
            {
                return false; // Can't confirm exit. Keep every file for a later check.
            }
        }
        // One reader per redirected pipe. Neither the guardian nor the self-test
        // waits for every descendant to release its copy of the write handles.
        static void Drain(Process process,StreamReader errors,Action<byte[],int> onError,
            StreamReader output=null,Action<byte[],int> onOutput=null)
        {
            var err=((FileStream)errors.BaseStream).SafeFileHandle;
            var stdout=output==null?null:((FileStream)output.BaseStream).SafeFileHandle;
            var buffer=new byte[8192];
            bool Pump(SafeFileHandle pipe,Action<byte[],int> consume)
            {
                uint available,read;
                if(pipe==null||!PeekNamedPipe(pipe,IntPtr.Zero,0,IntPtr.Zero,out available,IntPtr.Zero)||available==0||
                    !ReadFile(pipe,buffer,Math.Min((uint)buffer.Length,available),out read,IntPtr.Zero)||read==0)return false;
                consume(buffer,(int)read);
                return true;
            }
            var clock=Stopwatch.StartNew();
            long exited=-1;
            for(;;)
            {
                if(exited<0&&process.WaitForExit(0))exited=clock.ElapsedMilliseconds;
                if(exited>=0&&clock.ElapsedMilliseconds-exited>=350)return;
                // Only the isolated probe has a time limit. A live game is never stopped.
                if(output!=null&&exited<0&&clock.ElapsedMilliseconds>=60000)
                {
                    if(!StopTimedOutProbe(process))throw new ProbeExitPending(process.StartInfo.WorkingDirectory);
                    throw new TimeoutException(Ui.T("自检超时，请检查显卡驱动。"));
                }
                bool received=Pump(err,onError);
                received|=Pump(stdout,onOutput);
                if(received)continue;
                if(exited>=0)return;
                process.WaitForExit(50);
            }
        }
        internal static bool HasDiagnostic(int result)=>result==2||result==3||result==4||
            result==ScriptFailed||result==StatsIncomplete||result==RenderWarnings||result==DumpFound;
        internal static int WaitForWorker(Process worker,out string reason)
        {
            // .NET Framework leaves requested standard streams open after Process.Dispose().
            var log=new WorkerLog();
            using(var errors=worker.StandardError)Drain(worker,errors,(data,count)=>{
                for(int i=0;i<count;i++)log.Accept((char)data[i]);
            });
            log.Accept('\n');
            int result=worker.ExitCode;
            reason=HasDiagnostic(result)?log.Diagnostic:"";
            return result;
        }
        internal static string ReadProbe(Process probe,out string detail)
        {
            // Drain both streams fairly even when one is full. Bound retained diagnostics.
            using(var errors=probe.StandardError)
            using(var output=probe.StandardOutput)
            using(var notes=new MemoryStream())
            using(var report=new MemoryStream())
            {
                Drain(probe,errors,(bytes,n)=>notes.Write(bytes,0,Math.Min(n,8192-(int)notes.Length)),
                    output,(bytes,n)=>report.Write(bytes,0,Math.Min(n,1048576-(int)report.Length)));
                detail=errors.CurrentEncoding.GetString(notes.GetBuffer(),0,(int)notes.Length).Trim();
                return output.CurrentEncoding.GetString(report.GetBuffer(),0,(int)report.Length);
            }
        }
        internal static int Worker(string[] argv)
        {
            try
            {
                int limit=ReadLimit(ref argv);
                bool materials=argv.Length>=5&&argv.Last()=="--materials";
                if(materials)argv=argv.Take(argv.Length-1).ToArray();
                bool warmup=argv.Length>=5&&argv.Last()=="--warmup";
                if(warmup)argv=argv.Take(argv.Length-1).ToArray();
                bool texture=argv.Length>=5&&argv.Last()=="--hd";
                if(texture)argv=argv.Take(argv.Length-1).ToArray();
                bool expanded=argv.Length>=5&&argv.Last()=="--large-horde";
                bool crowd=expanded||(argv.Length>=5&&argv.Last()=="--crowd");
                if(crowd)argv=argv.Take(argv.Length-1).ToArray();
                bool stock=argv.Length==5&&argv[4]=="--stock";
                Assert((argv.Length==4||stock||(argv.Length==6&&argv[4]=="--vulkan"))&&argv[1]=="--desk-render",Ui.T("启动参数不正确。"));
                Assert(!warmup||(argv.Length==4&&!texture),Ui.T("场景预热仅支持 64 位 D3D9，请先关闭高清纹理按需加载。"));
                Assert(!stock||!materials,Ui.T("原版对照不加载临时材质包。"));
                Assert(!stock||!texture,Ui.T("原版对照不支持纹理按需加载。"));
                string key=argv[3];
                bool lab=key!=null&&key.StartsWith("horde-",StringComparison.Ordinal);
                bool map=LaunchMap.IsKey(key);
                Assert(map||lab||key=="menu"||key=="hotel"||key=="quick",Ui.T("启动参数不正确。"));
                var plan=lab?HordePlan.Decode(key):null;
                return new RenderBridge(argv[2]).Run(key=="hotel"||key=="quick",argv.Length==6?argv[5]:null,key=="quick",stock,plan,crowd,expanded,texture,limit,warmup,materials,map?key:null);
            }
            catch(Exception e)
            {
                WriteWorkerError(e.GetBaseException().Message);
                return 2;
            }
        }
        internal static string Tail(string path)
        {
            Dir(Path.GetDirectoryName(path));Regular(path);
            using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            using(var reader=new BinaryReader(file))
            {file.Position=Math.Max(0,file.Length-8192);return Encoding.ASCII.GetString(reader.ReadBytes(8192));}
        }
        internal static string RunProbe(string root,string archive=null)
        {
            if(archive==null)return ProbeCore(root,null);
            return ProbeVulkan(root,VulkanPackage.Load(archive));
        }
        static string ProbeVulkan(string root,byte[] vk)
        {
            try{return ProbeCore(root,vk);}
            catch(Exception e){throw new InvalidDataException(Ui.T("Vulkan 自检未通过。请检查显卡驱动，或选择 Direct3D 9。")+e.GetBaseException().Message);}
        }
        // Wait for the process from this isolated self-test only. Other running
        // games and probes are never signalled, waited on or terminated.
        static void WaitForProbeHost(string host)
        {
            var group=Process.GetProcessesByName("DeskRender64");
            try
            {
                foreach(var child in group)
                {
                    string image;
                    try{image=child.MainModule.FileName;}
                    catch(InvalidOperationException){continue;}
                    catch(System.ComponentModel.Win32Exception){continue;}
                    if(String.Equals(image,host,StringComparison.OrdinalIgnoreCase)&&!child.WaitForExit(18000))
                        throw new TimeoutException(Ui.T("渲染自检仍在退出，已保留临时目录 ")+Path.GetDirectoryName(host));
                }
            }
            finally{foreach(var child in group)child.Dispose();}
        }
        static string ProbeCore(string root,byte[] vk)
        {
            string store=Journal.Store(root);
            var home=Path.GetDirectoryName(store);
            if(!Exists(home))Directory.CreateDirectory(home);Dir(home);
            if(!Exists(store))Directory.CreateDirectory(store);Dir(store);
            string folder=Path.Combine(store,"test-"+Guid.NewGuid().ToString("N"));
            string sub=Path.Combine(folder,"DeskRender"),exe=Path.Combine(folder,"DeskProbe32.exe");
            string client=Path.Combine(folder,"dxvk_d3d9.dll"),host=Path.Combine(sub,"DeskRender64.exe");
            var a=Payload(Probe);var b=Payload(Client);var c=Payload(Host);
            string library=Path.Combine(sub,VulkanPackage.Runtime);
            Make(folder);
            bool keepFolder=false;
            try
            {
                Make(sub);Put(exe,a);Put(client,b);Put(host,c);
                if(vk!=null)Put(library,vk);
                var proc=new ProcessStartInfo(exe,"-insecure -windowed -vulkan"+(vk!=null?" -desk-vulkan":"")){WorkingDirectory=folder,
                    CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true};
                using(var locked=Pin(library,vk))
                using(var p=Process.Start(proc))
                {
                    string detail,report;
                    try{report=ReadProbe(p,out detail);}
                    catch(ProbeExitPending){keepFolder=true;throw;}
                    try{WaitForProbeHost(host);}
                    catch(TimeoutException){keepFolder=true;throw;}
                    string failure=Ui.T("渲染自检未通过。")+detail.Substring(0,Math.Min(180,detail.Length));
                    // A probe can fail before the Vulkan host creates its log.
                    if(p.ExitCode!=0&&detail.Length!=0)throw new InvalidDataException(failure);
                    if(vk!=null)
                    {
                        string log=Path.Combine(sub,"host.log");
                        Assert(Exists(log)&&Tail(log).Contains("verified backend=Vulkan"),Ui.T("未检测到 DXVK 的 Vulkan 设备。"));
                    }
                    Assert(p.ExitCode==0&&report.Contains("PASS renderer")&&
                        (vk!=null?report.Contains("PASS Vulkan comparison"):report.Contains("RGB different=0/")),
                        failure);
                    return report;
                }
            }
            finally
            {
                if(!keepFolder)
                {
                    Dir(folder);
                    if(Exists(sub))
                    {
                        WaitForProbeHost(host);
                        Dir(sub);RemoveOwned(host,Hash(c));
                        if(vk!=null)RemoveOwned(library,Hash(vk));
                        foreach(var name in new[]{"client.log","host.log"})
                        {
                            var file=Path.Combine(sub,name);if(Exists(file)){Regular(file);File.Delete(file);}
                        }
                        if(!Directory.EnumerateFileSystemEntries(sub).Any())Directory.Delete(sub);
                    }
                    RemoveOwned(exe,Hash(a));RemoveOwned(client,Hash(b));
                    if(!Directory.EnumerateFileSystemEntries(folder).Any())Directory.Delete(folder);
                }
            }
        }
    }
}
