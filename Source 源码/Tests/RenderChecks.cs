#if VERIFICATION
using System;
using System.IO;
using System.Linq;
using System.Text;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    internal static partial class RenderChecks
    {
        static int count;
        static void ExpectStop(Action body,string title)
        {
            bool stopped=false;
            try{body();}
            catch(InvalidDataException){stopped=true;}
            catch(System.Security.Cryptography.CryptographicException){stopped=true;}
            Test(stopped,title);
        }
        static void Test(bool result,string title)
        {
            if(!result)throw new Exception("FAIL "+title);
            ++count;Console.WriteLine("PASS "+title);
        }
        static void CheckMapStart(string root,RenderBridge b,string list,string original)
        {
            var cfg=Directory.CreateDirectory(Path.Combine(root,@"left4dead2\cfg")).FullName;
            var maps=Directory.CreateDirectory(Path.Combine(root,@"left4dead2\maps")).FullName;
            var level=Path.Combine(maps,"c1m1_hotel.bsp");
            File.WriteAllBytes(level,Encoding.ASCII.GetBytes("VBSP").Concat(new byte[1032]).ToArray());
            File.WriteAllText(list,original,Encoding.ASCII);
            var map=LaunchMap.Discover(root,System.Threading.CancellationToken.None).Single(x=>x.Id=="c1m1_hotel");
            var enabled=RenderBridge.EnabledWorkshop(root);
            MapStart prepare()=>MapStart.Prepare(root,map,60,enabled);
            var session=prepare();
            Test(MapStart.Prepare(root,null,60,enabled)==null&&MapStart.Prepare(root,map,60,Array.Empty<string>())==null&&
                RenderBridge.BuildArgs(false,false,false,true,null,map:map).EndsWith("+sv_lan 1 +map c1m1_hotel"),
                "no wait files for menu or no Workshop items");
            Test(prepare().FileName!=session.FileName&&session.FileName.Length<32&&
                MapStart.Decode(root,session.Ticket).FileName==session.FileName,"per-session map file names and recovery");
            foreach(var bad in new[]{session.Ticket+"|x",session.Ticket.Replace("ds","../"),session.Ticket.Replace("hotel","hotel;quit"),
                session.Ticket.Replace("|60","|059"),session.Ticket.Replace("|60","|123"),session.Ticket.Replace("hotel","hotel\n")})
                ExpectStop(()=>MapStart.Decode(root,bad),"invalid map ticket does not supply a path, command or cap");
            ExpectStop(()=>RenderBridge.BuildArgs(false,false,false,true,null,mapStart:session),"menu cannot inherit map script");
            ExpectStop(()=>b.Deploy(stock:true,mapStart:MapStart.Decode(root+"other",session.Ticket)),"map ticket bound to one installation");
            foreach(int rate in RenderBridge.FrameLimits)
            {
                var choice=MapStart.Prepare(root,map,rate,enabled);
                string args=RenderBridge.BuildArgs(false,true,false,false,null,limit:rate,map:map,mapStart:choice);
                Test(args.EndsWith("+sv_lan 1 +exec "+choice.FileName)&&!args.Contains("+wait")&&!args.Contains("+quit")&&
                    !args.Contains("+map")&&args.StartsWith("-insecure ",StringComparison.Ordinal),"one selected-map bootstrap at limit "+rate);
            }
            string script=Path.Combine(cfg,session.FileName);
            string flag=Path.ChangeExtension(script,null)+"g.cfg";
            b.Deploy(stock:true,mapStart:session);
            var commands=File.ReadAllText(script);
            Test(commands.Contains("\"map c1m1_hotel\"")&&!commands.Contains("quit")&&!commands.Contains("sv_cheats")&&
                commands.Length<8192&&File.Exists(flag)&&Hash(b.Engine)==RenderBridge.Stock,"bounded local commands and no stock renderer change");
            var recovery=new RenderBridge(root);
            recovery.Lab(out _,out _,out _,out var monitor);
            using(session.Pin())
            {
                session.Advance(1000);session.Advance(2500);
                Test(monitor.Observe()==MapStart.Phase.Waiting,"the stale pre-launch list cannot release a map");
                File.WriteAllText(list,"\"AddonList\" { \"workshop/12.vpk\" \"1\"");
                session.Advance(3000);session.Advance(3900);
                Test(session.State==MapStart.Phase.Waiting,"partial write waits for another startup revision");
                File.WriteAllText(list,original.Replace("12.vpk","42.vpk"));
                session.Advance(4100);session.Advance(4900);
                Test(session.State==MapStart.Phase.Waiting,"same number, different Workshop items cannot release a map");
                File.WriteAllText(list,"\"AddonList\" { \"extra.vpk\" \"1\" \"workshop/12.VPK\" \"1\" }");
                session.Advance(5000);session.Advance(5499);
                Test(session.State==MapStart.Phase.Waiting,"wait for stable list");
                session.Advance(5500);
                Test(session.State==MapStart.Phase.Ready&&monitor.Observe()==MapStart.Phase.Ready,"fresh complete list opens the map once");
                File.WriteAllText(list,original);
                session.Advance(50000);
                Test(monitor.Observe()==MapStart.Phase.Ready,"no second command after the map is released");
            }
            recovery.Restore();b.Restore();
            Test(!File.Exists(script)&&!File.Exists(flag)&&!b.Pending&&File.ReadAllText(list)==original,"a new guardian restores only the temporary files");
            session=prepare();
            b.Deploy(mapStart:session);
            using(session.Pin())
            {
                session.Advance(MapStart.DeadlineMs);
                File.WriteAllText(list,original+" ");
                session.Advance(46000);session.Advance(48000);
                Test(session.State==MapStart.Phase.Stopped&&session.Observe()==MapStart.Phase.Stopped,"time out at menu without late map switch");
            }
            script=Path.Combine(cfg,session.FileName);
            File.WriteAllText(script,"changed");
            bool held=false;
            try{recovery.Restore();}catch(IOException){held=true;}
            Test(held&&b.Pending&&File.ReadAllText(script)=="changed"&&Hash(b.Engine)==RenderBridge.Stock,
                "map conflict preserves foreign data and restores renderer first");
            File.Delete(script);recovery.Restore();
            Test(!b.Pending&&!Directory.EnumerateFiles(cfg).Any(),"map recovery resumes once conflict is resolved");
            Test(MapStart.SteamWait(root),"an enabled Workshop list retains Steam's preset delay");
            File.Delete(list);
            Test(!MapStart.SteamWait(root),"no Workshop files or list on a clean installation");
            string addons=Path.Combine(root,AddonsDir);
            var cached=Directory.CreateDirectory(Path.Combine(addons,"workshop")).FullName;
            string download=Path.Combine(cached,"55.vpk");
            File.WriteAllText(download,"cached");
            Test(MapStart.SteamWait(root),"Steam retains its wait before first Workshop registration");
            session=MapStart.Prepare(root,map,0,RenderBridge.EnabledWorkshop(root));
            b.Deploy(stock:true,mapStart:session);
            using(session.Pin())
            {
                File.WriteAllText(list,"\"AddonList\" { \"only-local.vpk\" \"1\" }");
                session.Advance(100);session.Advance(700);
                Test(session.State==MapStart.Phase.Waiting,"local-only first revision cannot stand in for cached Workshop packages");
                File.WriteAllText(list,"\"AddonList\" { \"workshop/55.vpk\" \"0\" }");
                session.Advance(900);session.Advance(1500);
                Test(session.State==MapStart.Phase.Ready,"the game can register a previously unknown item as disabled");
            }
            recovery.Restore();
            Test(MapStart.Prepare(root,map,60,RenderBridge.EnabledWorkshop(root))==null&&MapStart.SteamWait(root),
                "Desk ignores known disabled items while Steam retains its original parameters with downloaded files");
            File.WriteAllText(list,original);
            session=prepare();
            b.Deploy(stock:true,mapStart:session);
            using(session.Pin())
            {
                File.WriteAllText(list,original+"  ");
                session.Advance(500);
                string signal=Path.Combine(cfg,Path.GetFileNameWithoutExtension(session.FileName)+"g.cfg");
                using(File.OpenRead(signal))
                {
                    session.Advance(1100);
                    Test(session.State==MapStart.Phase.Waiting,"a busy signal does not terminate the guardian");
                }
                session.Advance(1300);session.Advance(1900);
                Test(session.State==MapStart.Phase.Ready,"temporary sharing conflicts are retried safely");
            }
            recovery.Restore();
            File.Delete(download);Directory.Delete(cached);Directory.Delete(addons);
            File.Delete(list);File.Delete(level);Directory.Delete(maps);Directory.Delete(cfg);
        }
        static void CheckStack(string root,RenderBridge b,byte[] vk)
        {
            var image=GameStack.Fixture();
            var variant=GameStack.CopyOf(image);
            Test(GameStack.Capacity==2*1024*1024&&Hash(image)==GameStack.Original&&Hash(variant)==GameStack.Expanded&&
                image.Where((x,i)=>x!=variant[i]).Count()==2&&BitConverter.ToInt32(variant,324)==4096,
                "known stack image only changes reserve and checksum, never commit or original");
            var different=(byte[])image.Clone();different[0]^=1;
            ExpectStop(()=>GameStack.CopyOf(different),"unrecognised launcher with identical reserve rejected");
            ExpectStop(()=>GameStack.CopyOf(new byte[16]),"short launcher rejected");
            var stack=new GameStack(root);
            var pool=CrowdPool.Prepare(root);
            var high=HordeFiles.Prepare(root,HordePlan.Decode("horde-3-780-0"));
            ExpectStop(()=>GameStack.Decode(root,stack.Ticket+"|extra"),"reject forged stack field");
            ExpectStop(()=>b.Deploy(null,null,true,null,stack),"stack requires matching crowd option");
            ExpectStop(()=>b.Deploy(null,null,true,pool,new GameStack(Path.Combine(root,"other"))),"stack cannot cross installations");
            b.Deploy(null,null,true,pool,stack);
            CrowdPool cp;GameStack restored;
            Test(b.Lab(out cp,out restored)==null&&cp!=null&&restored!=null&&restored.Active&&
                Hash(stack.Backup)==GameStack.Original&&Hash(b.Engine)==RenderBridge.Stock&&!File.Exists(stack.Stage),
                "native renderer and protected recovery ticket for both enhancements");
            using(stack.PinBackup())
            using(stack.Pin())
            {
                bool locked=false;
                try{using(File.OpenWrite(b.Executable)){} }catch(IOException){locked=true;}
                Test(locked&&stack.Active,"session launcher is held read-only");
                locked=false;
                try{using(File.OpenWrite(stack.Backup)){} }catch(IOException){locked=true;}
                Test(locked&&stack.Active,"original launcher is also held read-only");
            }
            new RenderBridge(root).Restore();b.Restore();
            Test(!b.Pending&&Hash(b.Executable)==GameStack.Original&&!File.Exists(cp.Target),"recovery after restart is idempotent");
            b.Deploy(vk,high,false,pool,stack);
            Test(b.Lab(out cp,out restored).Plan.Key==high.Plan.Key&&restored.Active&&!File.Exists(high.Script)&&
                Hash(b.Engine)!=RenderBridge.Stock&&File.Exists(b.VulkanPath),"all options recovered without prematurely arming the horde");
            File.WriteAllText(b.Engine,"external");
            ExpectStop(()=>b.Restore(),"foreign graphics provider blocks only its own recovery");
            Test(b.Pending&&Hash(b.Executable)==GameStack.Original&&!File.Exists(pool.Target),"launcher restored even on renderer conflict");
            File.Delete(b.Engine);b.Restore();
            b.Deploy(null,null,false,pool,stack);
            File.WriteAllBytes(b.Executable,different);
            bool kept=false;
            try{b.Restore();}catch(IOException){kept=true;}
            Test(kept&&b.Pending&&Hash(b.Executable)==Hash(different)&&Hash(stack.Backup)==GameStack.Original&&
                Hash(b.Engine)==RenderBridge.Stock&&!File.Exists(pool.Target),"preserve changed launcher and original, recover independent components");
            File.WriteAllBytes(b.Executable,variant);b.Restore();
            b.Deploy(null,null,true,pool,stack);
            File.WriteAllBytes(stack.Backup,different);kept=false;
            ExpectStop(()=>{using(stack.PinBackup()){} },"reject modified original immediately before process creation");
            try{b.Restore();}catch(IOException){kept=true;}
            Test(kept&&b.Pending&&!stack.Active&&Hash(b.Executable)==GameStack.Expanded&&Hash(stack.Backup)==Hash(different),
                "do not install mismatched backup");
            File.WriteAllBytes(stack.Backup,image);b.Restore();
            b.Deploy(null,null,true,pool,stack);
            File.WriteAllText(stack.Stage,"external");kept=false;
            try{b.Restore();}catch(IOException){kept=true;}
            Test(kept&&b.Pending&&Hash(b.Executable)==GameStack.Original&&File.ReadAllText(stack.Stage)=="external",
                "staging conflict cannot strand modified launcher");
            File.Delete(stack.Stage);b.Restore();
            b.Deploy(null,null,true,pool);
            Test(b.Lab(out cp,out restored)==null&&restored==null&&Hash(b.Executable)==GameStack.Original,
                "legacy bone-only tickets never replace the launcher");
            b.Restore();
            Test(!b.Pending&&b.Check()==""&&Hash(b.Executable)==GameStack.Original,"normal launch ready after interrupted sessions");
        }
        static void CheckCrowd(string root,RenderBridge b,byte[] vk)
        {
            string dlc=Path.Combine(root,"left4dead2_dlc3");
            ExpectStop(()=>CrowdPool.Prepare(root),"no assumed DLC directory");
            Directory.CreateDirectory(dlc);
            string original=Path.Combine(root,@"left4dead2\bin\client.dll");
            Directory.CreateDirectory(Path.GetDirectoryName(original));
            ExpectStop(()=>CrowdPool.Prepare(root),"missing original client is unsupported");
            var untouched=CrowdPool.Example();
            var alien=CrowdPool.Example();alien[0]^=1;
            File.WriteAllBytes(original,alien);
            ExpectStop(()=>CrowdPool.Prepare(root),"same length and pool size do not prove a known build");
            Test(!b.Pending&&b.Check()==""&&Hash(original)==Hash(alien),"unrecognised client does not block conventional paths");
            File.WriteAllBytes(original,untouched);
            var pool=CrowdPool.Prepare(root);
            ExpectStop(()=>CrowdPool.Decode(root,pool.Ticket+"|other"),"fixed ownership format");
            Test(pool.MadeBin&&!pool.Loaded(0)&&CrowdPool.Decode(root,pool.Ticket).Target==pool.Target,"module verification not inferred from a ticket");
            using(var self=System.Diagnostics.Process.GetCurrentProcess())
            {
                var actual=self.MainModule.FileName;
                Test(CrowdPool.HasExactModule(self.Id,actual),"complete module snapshot confirms the expected file");
                Test(!CrowdPool.HasExactModule(self.Id,Path.Combine(root,"missing",Path.GetFileName(actual)))&&
                    !CrowdPool.HasExactModule(0,actual),"module name alone or an invalid process never confirms a load");
            }
            string args=RenderBridge.BuildArgs(false,false,false,true,null,true);
            Test(args=="-insecure -windowed -novid +sv_lan 1"&&!args.Contains("cheats")&&!args.Contains("script")&&!args.Contains("z_common"),
                "standalone expansion never adds spawns, cheats or a limit");
            Test(RenderBridge.BuildArgs(true,true,false,false,null,true)==RenderBridge.Arguments(true,true),"independent Vulkan plus expansion");
            var high=HordeFiles.Prepare(root,HordePlan.Decode("horde-3-780-0"));
            Test(high.Plan.Dense&&HordePlan.Decode("horde-1-720-0-c14").Dense&&HordePlan.Decode("horde-2-720-1500").Dense&&
                !HordePlan.Decode("horde-3-420-0").Dense,"explicit dense trial boundary");
            ExpectStop(()=>b.Deploy(null,high,true),"no unprotected dense trial");
            b.Deploy(null,null,true,pool);
            CrowdPool seen;
            Test(b.Lab(out seen)==null&&seen!=null&&seen.MadeBin&&Hash(b.Engine)==RenderBridge.Stock&&!File.Exists(b.HostPath),
                "native expansion without VScript or renderer substitution");
            using(pool.Pin())
            {
                Test(File.ReadAllBytes(pool.Target).SequenceEqual(CrowdPool.Example(4<<20))&&Hash(original)==CrowdPool.Stock&&!File.Exists(pool.Stage),
                    "verified temporary client only changes the pool size");
            }
            new RenderBridge(root).Restore();
            Test(!Directory.Exists(pool.Folder)&&!b.Pending&&Hash(original)==CrowdPool.Stock,"recover after guardian restart, remove owned empty directory");
            b.Deploy(vk,high,false,pool);
            Test(b.Lab(out seen).Plan.Key==high.Plan.Key&&seen!=null&&File.Exists(pool.Target)&&File.Exists(b.VulkanPath)&&
                !File.Exists(high.Script)&&Hash(b.Engine)!=RenderBridge.Stock,"Vulkan plus pool plus deferred script are a single transaction");
            high.Install();
            Test(Hash(high.Script)==high.HashValue,"deferred script can be staged");
            File.WriteAllBytes(pool.Target,alien);
            bool kept=false;
            try{new RenderBridge(root).Restore();}catch(IOException){kept=true;}
            Test(kept&&b.Pending&&Hash(b.Engine)==RenderBridge.Stock&&Hash(pool.Target)==Hash(alien)&&!File.Exists(high.Script)&&
                !File.Exists(b.VulkanPath),"changed client retained, renderer and script restored independently");
            File.Delete(pool.Target);b.Restore();
            Test(!b.Pending&&!Directory.Exists(pool.Folder),"retry after external file moved");
            Directory.CreateDirectory(pool.Folder);
            File.WriteAllBytes(pool.Target,untouched);
            Test(b.Check()==CrowdPool.Conflict,"pre-existing DLC override reported on all entry points");
            ExpectStop(()=>CrowdPool.Prepare(root),"do not overwrite a user client");
            ExpectStop(()=>b.Deploy(),"do not combine with unknown client");
            Test(!b.Pending&&Hash(pool.Target)==CrowdPool.Stock,"no adoption of external files");
            File.Delete(pool.Target);
            pool=CrowdPool.Prepare(root);
            b.Deploy(null,null,false,pool);
            File.Move(pool.Target,pool.Stage);
            b.Restore();
            Test(Directory.Exists(pool.Folder)&&!b.Pending&&!File.Exists(pool.Stage),"recover staged copy and keep a pre-existing bin");
            Directory.Delete(pool.Folder);
            pool=CrowdPool.Prepare(root);
            b.Deploy(null,null,false,pool);
            var other=Path.Combine(pool.Folder,"other-file.txt");
            File.WriteAllText(other,"keep");
            File.WriteAllText(b.Engine,"foreign");
            ExpectStop(()=>b.Restore(),"external renderer stops replacement");
            Test(!File.Exists(pool.Target)&&File.ReadAllText(other)=="keep"&&b.Pending,"drop only owned client even on renderer conflict");
            File.Delete(b.Engine);b.Restore();
            File.Delete(other);Directory.Delete(pool.Folder);
            File.WriteAllBytes(original,alien);
            ExpectStop(()=>b.Deploy(null,null,false,pool),"recheck exact source immediately before creation");
            Test(!b.Pending&&!File.Exists(pool.Target)&&Hash(original)==Hash(alien),"source change leaves no deployment");
            File.WriteAllBytes(original,untouched);
            var stamp=new CrashStamp { Module="CLIENT.DLL", Code=0xC0000005, Offset=0x35FE1C, NullRead=true };
            Test(stamp.CrowdSignature,"same null read identified");
            stamp.NullRead=false;
            Test(!stamp.CrowdSignature,"other access at same location not classified");
        }
        static void CheckHorde(string root,RenderBridge bridge)
        {
            var plan=HordePlan.Decode("horde-2-300-500");
            Test(plan.Key=="horde-2-300-500"&&plan.Mode==2&&plan.Cap==300&&plan.Goal==500,"closed horde options roundtrip");
            foreach(string bad in new[]{"horde-4-300-0","horde-1-600-0","horde-2-300-0","horde-2-180-0500","horde-3-420-0 +quit","horde-1-300-500",
                "horde-1-300-0-c0","horde-1-300-0-c15","horde-1-300-0-c01","horde-1-300-0-c2","horde-1-300-0-c3 +quit",
                "horde-2-300-500-c4","horde-3-180-0-c14","horde-1-300-0-c../data"})
                ExpectStop(()=>HordePlan.Decode(bad),"reject invalid mode "+bad);
            ExpectStop(()=>plan.Script("../../other"),"owned script name only");
            const string token="0123456789abcdef";
            var guard=HordePlan.Decode("horde-1-180-0").Commands(token);
            Test(guard.Contains("+sv_lan 1")&&guard.Contains("+wait 3600 +map c2m1_highway")&&!guard.Contains("+god")&&!guard.Contains("+director_stop")&&!guard.Contains("+quit"),"guard keeps ordinary gameplay");
            Test(CampaignStart.All.Length==14 && CampaignStart.All.Select(m=>m.Map).Distinct().Count()==14 &&
                CampaignStart.All.All(m=>System.Text.RegularExpressions.Regex.IsMatch(m.Map,@"\Ac[0-9]{1,2}m1_[a-z_]+\z")),
                "closed set of 14 distinct official starts");
            foreach(var map in CampaignStart.All)
            {
                var p=HordePlan.Decode(new HordePlan(1,300,0,map.Id).Key);
                Test(p.Start==map && p.Commands(token).Contains("+map "+map.Map+" ")&&
                    Encoding.ASCII.GetString(p.Script(token)).Contains("map = \""+map.Map+"\"")&&
                    HordeFiles.Decode(root,HordeFiles.Prepare(root,p).Ticket).Plan.Key==p.Key,
                    "same guard map in launch, script and recovery "+map.Map);
            }
            var map14=CampaignStart.Find(14);
            var mapDir=Directory.CreateDirectory(Path.Combine(root,map14.Folder,"maps"));
            var file14=Path.Combine(mapDir.FullName,map14.Map+".bsp");
            Test(!map14.Available(root),"no launch option for a missing map");
            File.WriteAllBytes(file14,new byte[1036]);
            Test(!map14.Available(root),"exclude unrelated BSP data");
            File.WriteAllBytes(file14,Encoding.ASCII.GetBytes("VBSP"));
            Test(!map14.Available(root),"exclude truncated BSP");
            File.WriteAllBytes(file14,Encoding.ASCII.GetBytes("VBSP").Concat(new byte[1032]).ToArray());
            Test(map14.Available(root)&&!CampaignStart.Find(1).Available(root),"identify a locally available official start");
            File.Delete(file14);
            var steps=HordePlan.Decode("horde-3-420-0").Commands(token);
            Test(steps.Contains("+sb_stop 1")&&steps.EndsWith("+wait 2700 +wait 2700 +quit",StringComparison.Ordinal)&&!plan.Commands(token).Contains("+quit"),"only staircase auto-exits");
            var code=Encoding.ASCII.GetString(plan.Script(token));
            Test(code.Contains(token)&&!code.Contains("@")&&code.Contains("GetListenServerHost")&&code.Contains("IsDedicatedServer")&&code.Contains("!IsPlayerABot(person)")&&code.Contains("s.cap-s.queue")&&!code.Contains(".Kill("),"local session, headroom and no deletion");
            var fresh=HordeFiles.Prepare(root,plan);
            bridge.Deploy(null,fresh,true);
            Test(Directory.Exists(Path.GetDirectoryName(fresh.Signal))&&File.Exists(fresh.Script),"create missing script folders in a fresh library");
            bridge.Restore();
            Test(!Directory.Exists(Path.Combine(root,@"left4dead2\scripts"))&&!Directory.Exists(Path.Combine(root,@"left4dead2\ems")),"return fresh library to previous directory layout");
            var reused=HordeFiles.Prepare(root,plan);
            bridge.Deploy(null,reused,true);
            string extra=Path.Combine(Path.GetDirectoryName(reused.Signal),"from-the-game.txt");
            File.WriteAllText(extra,"other file");
            bridge.Restore();
            Test(File.ReadAllText(extra)=="other file","preserve files generated separately by the game");
            ExpectStop(()=>HordeFiles.Decode(root,fresh.Ticket.Substring(0,fresh.Ticket.Length-1)+"6"),"reject inconsistent directory ownership flags");
            Directory.CreateDirectory(Path.Combine(root,@"left4dead2\scripts"));
            Directory.CreateDirectory(Path.Combine(root,@"left4dead2\ems"));
            var lab=HordeFiles.Prepare(root,plan);
            ExpectStop(()=>RenderBridge.BuildArgs(false,false,false,true,lab,false,false,60),"scripted horde uses its own FPS cap");
            var native=RenderBridge.BuildArgs(false,false,false,true,lab);
            Test(native.StartsWith("-insecure ",StringComparison.Ordinal)&&!native.Contains("-vulkan")&&native.Contains("+script_execute desk10_"+lab.Id),"native renderer keeps private local horde");
            ExpectStop(()=>RenderBridge.BuildArgs(false,true,false,true,null),"reject mixed render paths");
            ExpectStop(()=>RenderBridge.BuildArgs(true,false,false,false,lab),"reject conflicting maps");
            bridge.Deploy(null,lab,true);
            Test(Hash(bridge.Engine)==RenderBridge.Stock&&!File.Exists(bridge.HostPath)&&bridge.Lab().Id==lab.Id&&Hash(lab.Script)==lab.HashValue,"native horde never replaces stock DLL");
            string line="DESK10 "+lab.Id+" 4 1 22 36 12 8 50 51 2 300 END\0";
            File.WriteAllText(lab.Signal,line,Encoding.ASCII);
            var pulse=lab.Pulse();
            Test(pulse!=null&&pulse.Live==22&&pulse.Peak==36&&pulse.Front==12&&pulse.Accepted==50,"read bounded real signal format");
            Test(HordePulse.Parse(line,token)==null&&HordePulse.Parse(line.Replace("22 36","42 36"),lab.Id)==null&&
                HordePulse.Parse(line.Replace("END",""),lab.Id)==null&&HordePulse.Parse(new string('x',193),lab.Id)==null,"reject wrong token, inconsistent counts and truncated input");
            bridge.Restore();
            Test(!bridge.Pending&&!Directory.Exists(lab.Folder)&&!File.Exists(lab.Signal),"remove only owned temporary assets");
            Directory.CreateDirectory(lab.Folder);
            var other=Path.Combine(lab.Folder,"untouched.nut");
            File.WriteAllText(other,"keep");
            lab=HordeFiles.Prepare(root,plan);
            bridge.Deploy(null,lab);
            File.WriteAllText(lab.Script,"changed");
            ExpectStop(()=>bridge.Restore(),"changed script is retained");
            Test(bridge.Pending&&Hash(bridge.Engine)==RenderBridge.Stock&&File.ReadAllText(lab.Script)=="changed","restore renderer before script conflict");
            File.WriteAllBytes(lab.Script,plan.Script(lab.Id));
            File.WriteAllText(lab.Signal,"foreign");
            ExpectStop(()=>bridge.Restore(),"unknown signal is retained");
            Test(File.ReadAllText(lab.Signal)=="foreign"&&!File.Exists(lab.Script),"never remove an unknown reading");
            File.Delete(lab.Signal);bridge.Restore();
            Test(!bridge.Pending&&File.ReadAllText(other)=="keep","idempotent recovery preserves neighbouring scripts");
        }
        static void CheckStreaming()
        {
            const string row="11:11:11.111 hd cold=25 bytes=494927872 peak=721751040 candidates=1234 checks=805 matched=601 evicted=602 idle=1 restored=99 restoredBytes=304872144 expired=478 longestUs=5304 errors=0";
            var hd=TextureStatus.Parse(row+"\r\n"+row.Replace("restored=99","restored=731"));
            Test(hd.Active&&hd.Current==494927872&&hd.Peak==721751040&&hd.Restored==99&&hd.Errors==0,
                "only the last complete HD report is used");
            Test(TextureStatus.Parse(row).Mode==0&&TextureStatus.Parse(row.Replace("721751040","1")+"\n").Mode==0,
                "truncated and inconsistent logical bytes rejected");
            Test(TextureStatus.Parse("11:11:11.111 hd bypass no verified sources\n").Mode==2&&
                TextureStatus.Parse("11:11:11.111 api=D3D9 frames=5\n").Mode==0,"fallback has a distinct state");
            var pendingHints="07:12:22.103 warmup images=57 buffers=204 mode=0";
            var pausedHints="07:12:24.332 warmup images=61 buffers=222 mode=1";
            var activeHints=WarmupStatus.Parse(pendingHints+"\r\n"+pausedHints);
            var stopHints=WarmupStatus.Parse(pendingHints+"\n"+pausedHints+"\n");
            Test(activeHints!=null&&activeHints.Mode==0&&activeHints.Images==57&&activeHints.Buffers==204,
                "warmup reads a complete record while the renderer is appending");
            var withShaders=WarmupStatus.Parse(pendingHints+" programs=381\n"+pausedHints+" programs=10");
            Test(activeHints.Programs==-1&&withShaders!=null&&withShaders.Programs==381&&
                withShaders.Summary.Contains("381")&&WarmupStatus.Parse(pendingHints+" programs=-1\n")==null&&
                WarmupStatus.Parse(pendingHints+" programs=1234567891234\n")==null,
                "only show completed program reuse counts, including older renderer reports");
            Test(stopHints!=null&&stopHints.Mode==1&&stopHints.Images==61&&stopHints.Buffers==222,
                "automatic stop supersedes active warmup counters");
            var views=pendingHints+" programs=90 redraws=738 peakMiB=2048 copies=1";
            var firstWrites=WarmupStatus.Parse(views+" initial=3 skipped=1048576\r\n");
            Test(firstWrites!=null&&firstWrites.InitialWrites==3&&firstWrites.SkippedBytes==1048576&&firstWrites.Details.Contains("MiB")&&
                WarmupStatus.Parse(views+" initial=0 skipped=0\n").InitialWrites==0&&
                WarmupStatus.Parse(views+" initial=0 skipped=1\n")==null&&
                WarmupStatus.Parse(views+" initial=1 skipped=16383\n")==null&&
                WarmupStatus.Parse(views+" initial=1 skipped=16777217\n")==null&&
                WarmupStatus.Parse(views+" initial=1 skipped=999999999999999999\n")==null&&
                WarmupStatus.Parse(views+" initial=999999999999 skipped=16384\n")==null&&
                WarmupStatus.Parse(views+" initial=1 skipped=16384\n").InitialWrites==1&&
                WarmupStatus.Parse(views+" initial=1 skipped=16777216\n").InitialWrites==1&&
                WarmupStatus.Parse(views+"\n"+views+" initial=1 skipped=4194").InitialWrites==0,
                "consistent cumulative transfer totals and old or partial reports");
            var reuse=WarmupStatus.Parse(views+"\r\n"+pausedHints+" programs=90 redraws=");
            Test(reuse!=null&&reuse.Redraws==738&&reuse.Programs==90&&reuse.Copies==1&&reuse.PeakMiB==2048&&
                reuse.Summary.Contains("738")&&reuse.Details.Contains("90")&&reuse.Details.Contains("MiB"),
                "redraws count only real reuse, ignoring the next incomplete host line");
            Test(WarmupStatus.Parse(views.Replace("copies=1","copies=2")+"\n").Copies==2&&
                WarmupStatus.Parse(pendingHints+" programs=0 redraws=0 peakMiB=0 copies=0\n").Copies==0&&
                WarmupStatus.Parse(views.Replace("2048","2049")+"\n")==null&&
                WarmupStatus.Parse(views.Replace("copies=1","copies=0")+"\n")==null&&
                WarmupStatus.Parse(views.Replace("copies=1","copies=3")+"\n")==null&&
                WarmupStatus.Parse(views.Replace("2048","0")+"\n")==null&&
                WarmupStatus.Parse(views.Replace("738","-1")+"\n")==null,
                "redraw status distinguishes release and fallback and rejects inconsistent data");
            Test(WarmupStatus.Parse(null)==null&&WarmupStatus.Parse(pendingHints)==null&&
                WarmupStatus.Parse(pendingHints.Replace("mode=0","mode=5")+"\n")==null&&
                WarmupStatus.Parse(pendingHints.Replace("204","1234567891234")+"\n")==null,
                "absent, partial or malformed warmup counters never invent a status");
            var status=TextureStatus.Parse(row.Replace("errors=0","errors=2")+"\n");
            status.Merge(hd);
            Test(status.Errors==2&&status.Info(true).Contains("失败"),"an observed texture error stays visible");
            Test(RenderBridge.BuildArgs(false,false,false,false,null)==RenderBridge.Arguments(false)&&
                 RenderBridge.BuildArgs(true,true,true,false,null,true,true)=="-insecure -windowed -vulkan -novid -desk-hd -desk-vulkan +sv_lan 1 +wait 9000 +map c1m1_hotel +wait 9000 +quit",
                 "HD is opt-in and preserves quick-test and Vulkan arguments");
            ExpectStop(()=>RenderBridge.BuildArgs(false,false,false,true,null,false,true),"reject HD on stock D3D9");
            Test(hd.Export().SequenceEqual(new[]{"开启","721751040","99","0"})&&
                new TextureStatus().Export().SequenceEqual(new[]{"关闭","","",""})&&status.Setting=="恢复异常",
                "HD exports distinguish disabled, active, failed and measured zero");
            var sample=new RenderSample {Game=55,Host=56,Texture=hd};
            var at=new DateTime(2026,12,28,1,0,0,DateTimeKind.Utc);
            var f=new Flight {Pid=55,Start=at,End=at,Backend=1};
            string prior=f.Encode();
            f.Observe(sample,at);
            var text=f.Encode();
            var again=Flight.Decode(text);
            Test(again.Texture.Active&&again.Texture.Peak==hd.Peak&&again.Texture.Restored==99&&
                again.Encode()==text&&again.Api.Contains("纹理按需"),"HD flight metrics survive round trip");
            Test(Flight.Decode(prior).Encode()==prior&&text.StartsWith("HD1:")&&!prior.Contains("HD1:"),
                "legacy flight bytes and ordinary runs unchanged");
            ExpectStop(()=>Flight.Decode("HD1:3,9999999999999,1,0/"+prior),"reject inflated texture history");
            var perf=new RenderRun {End=at,Scene=2,Total=new FrameTotals {Width=800,Height=600,Us=1000000,Frames=120}};
            var raw=perf.Line();perf.Observe(sample);
            Test(RenderRun.Decode(raw).Line()==raw&&RenderRun.Decode(perf.Line()).Texture.Active&&
                RenderRun.Decode(perf.Line()).Line()==perf.Line()&&RenderRun.Decode("HD1:1,490,0,0/"+raw)==null,
                "HD performance, old records and malformed status prefix");
            const string queue="11:11:11.111 hd prefetch requests=37 ready=27 prepared=83 used=64 fallback=72 bytes=102400 peakUs=4056\r\n";
            var pre=TextureStatus.Parse(queue+row+"\r\n"+queue.Replace("ready=27","ready=28"));
            Test(pre.Valid&&pre.Prefetch&&pre.Saved==91&&pre.Direct==72&&pre.PeakUs==4056&&
                pre.Detail.Contains("后台读完")&&pre.Info(true).Contains("同步补读")&&pre.Setting=="开启预取",
                "prefetch pairs complete records and separates preloaded, buffered and synchronous");
            Test(pre.Extra().SequenceEqual(new[]{"64","27","72","4056"})&&hd.Extra().All(x=>x==""),
                "legacy texture data has blank prefetch cells");
            Test(TextureStatus.Parse(queue.Replace("used=64","used=99")+row+"\n").Mode==0&&
                TextureStatus.Parse(queue.Replace("fallback=72","fallback=80")+row+"\n").Mode==0&&
                TextureStatus.Parse(queue.Replace("requests=37","requests=17")+row+"\n").Mode==0&&
                !TextureStatus.Parse(queue+"noise\n"+row+"\n").Prefetch,
                "reject inconsistent counters and never splice unrelated lines");
            perf.Texture=pre;f.Texture=pre;
            Test(perf.Line().StartsWith("HD2:")&&RenderRun.Decode(perf.Line()).Line()==perf.Line()&&
                Flight.Decode(f.Encode()).Encode()==f.Encode()&&Flight.Decode(f.Encode()).Texture.Saved==91&&
                RenderRun.Decode("HD2:3,1,1,0,2,1,11/"+raw)==null,
                "prefetch history round-trips without accepting impossible hit counts");
            pre.Merge(hd);
            Test(pre.Prefetch&&pre.PeakUs==4056&&pre.Direct==72,"retain measured prefetch counters across partial log reads");
        }

        static void CheckFinalTotals()
        {
            const string time="10:03:00.000 ";
            const string row=time+"session frames=1000 us=5000000 wait=3000000 syncs=6455 slow=66 stalls=30 size=1920x1080 changes=0\r\n";
            const string report=time+"api=D3D9 frames=1004 draws=250 calls=9000 batches=7123 live=0 created=22 upload=45 readback=0 active=0 peak=99 privateMiB=120 errors=0\r\n";
            const string ok=time+"writer ok host=1234\r\n",closed=time+"closed\r\n";
            const string error=time+"writer dropped=2 traceLost=1 writeErrors=1\r\n";
            const string client=row+ok,host=report+ok+closed;
            var final=RenderBridge.FinalTotals(row+time+"perf-reset\r\n"+client,report+host,false);
            Test(final!=null&&final.Frames==1000&&final.Us==5000000,"separate writer receipts after device resets");
            Test(RenderBridge.FinalTotals(client,host.Replace("frames=1004","frames=1001"),false)!=null&&
                RenderBridge.FinalTotals(client,host.Replace("frames=1004","frames=1000"),false)==null&&
                RenderBridge.FinalTotals(client,report+host.Replace("frames=1004","frames=1"),false)==null,
                "a first Present establishes the baseline, multiple resets may add more baselines");
            Test(RenderBridge.FinalTotals(client,host.Replace("host=1234","host=1235"),false)==null&&
                RenderBridge.FinalTotals(client+client.Replace("host=1234","host=1235"),host,false)==null&&
                RenderBridge.FinalTotals(client.Replace(" host=1234",""),host.Replace(" host=1234",""),false)==null&&
                RenderBridge.FinalTotals(client,host.Replace(" host=1234",""),false)==null,
                "never join reports from two different renderers or unbound receipts");
            foreach(var id in new[]{"1","4294967295"})
                Test(RenderBridge.FinalTotals(client.Replace("host=1234","host="+id),host.Replace("host=1234","host="+id),false)!=null,
                    "accept the ends of the positive DWORD range for the shared renderer ID");
            foreach(var id in new[]{"","0","00","01","01234","+1234","-1"," 1234","1234 ","1234.0","１２３４","4294967296","10000000000"})
                Test(RenderBridge.FinalTotals(client.Replace("host=1234","host="+id),host.Replace("host=1234","host="+id),false)==null,
                    "reject invalid or noncanonical renderer IDs even if both receipts agree");
            Test(RenderBridge.FinalTotals(time+"writer unavailable, synchronous mode\r\n"+client.Replace("\r",""),
                host.Replace("D3D9","Vulkan").Replace("\r",""),true)!=null,"completed synchronous fallback and Vulkan LF tails");
            Test(FrameTotals.Parse(row+time+"session frames=4").Frames==1000&&
                RenderBridge.FinalTotals(row+time+"session frames=4\r\n"+ok,host,false)==null&&
                RenderBridge.FinalTotals(row+client.Replace("wait=3000000","wait=6000000"),host,false)==null,
                "live fallback never substitutes for a bad final row");
            Test(RenderBridge.FinalTotals(null,host,false)==null&&RenderBridge.FinalTotals(client,null,false)==null&&
                RenderBridge.FinalTotals(row,host,false)==null&&RenderBridge.FinalTotals(client,report+closed,false)==null&&
                RenderBridge.FinalTotals(client,report+ok,false)==null,"require both writer receipts and final close");
            Test(RenderBridge.FinalTotals(error+client,host,false)==null&&
                RenderBridge.FinalTotals(client,error+host,false)==null&&
                RenderBridge.FinalTotals("10!incomplete!\r\n"+client,host,false)==null&&
                RenderBridge.FinalTotals(client,"10!incomplete!\r\n"+host,false)==null,"writer loss overrides apparent success");
            Test(RenderBridge.FinalTotals(client.TrimEnd(),host,false)==null&&
                RenderBridge.FinalTotals(client,host.TrimEnd(),false)==null&&
                RenderBridge.FinalTotals(client+"x",host,false)==null&&
                RenderBridge.FinalTotals(client,host+"x",false)==null,"reject torn or superseded final lines");
            Test(RenderBridge.FinalTotals(row+"writer ok host=1234\r\n",host,false)==null&&
                RenderBridge.FinalTotals(client,report+closed+ok,false)==null&&
                RenderBridge.FinalTotals(client.Replace("10:03","10:99"),host,false)==null&&
                RenderBridge.FinalTotals(client,host.Replace(time,""),false)==null,"require ordered timestamped receipts");
            Test(RenderBridge.FinalTotals(client,host,true)==null&&
                RenderBridge.FinalTotals(client,host.Replace("frames=1004","frames=0"),false)==null&&
                RenderBridge.FinalTotals(client,host.Replace("draws=250","draws=18446744073709551616"),false)==null&&
                RenderBridge.FinalTotals(client,host.Replace("errors=0","errors=9223372036854775808"),false)==null&&
                RenderBridge.FinalTotals(client,host.Replace("errors=0","errors=-1"),false)==null&&
                RenderBridge.FinalTotals(client,report+host.Replace(" errors=0",""),false)==null,
                "validate the entire last host report and expected API");
            var start=new DateTime(2026,12,27,23,0,0,DateTimeKind.Utc);
            var run=new Flight{Backend=1,Scene=3,Pid=42,Start=start,End=start};
            run.Observe(new RenderSample{Game=42,Host=1234,Frames=500,Errors=0},start);
            var tail=report+host.Replace("errors=0","errors=2");
            Test(RenderBridge.FinalTotals(client,tail,false,run)!=null&&run.Errors==2,
                "an error after the last live sample survives the final host report");
            run.Seal(0,start.AddSeconds(5),true);
            var saved=Flight.Decode(run.Encode());
            Test(saved.Errors==2&&saved.Finished&&saved.HasExitCode&&saved.Exit==0&&!saved.StatsIncomplete&&!saved.Incomplete&&
                saved.Status=="正常退出 · 渲染错误 2"&&!saved.CanCompare&&RenderBridge.FinalResult(0,saved,true)==12&&
                saved.Rows.Count==1&&saved.ExportRows().All(a=>a[3]==saved.Status&&a[4]=="0"),
                "a quick test with rendering errors retains the real exit code and skips automatic comparison");
            run=new Flight{Backend=1,Scene=3,Pid=42,Start=start,End=start};
            run.Observe(new RenderSample{Game=42,Host=1234,Frames=501,Errors=5},start.AddSeconds(6));
            Test(RenderBridge.FinalTotals(client,tail,false,run)!=null&&run.Errors==5,
                "a lower terminal count cannot hide an observed rendering error");
            var foreign=host.Replace("errors=0","errors=99");
            Test(RenderBridge.FinalTotals(client,foreign.Replace("host=1234","host=7"),false,run)==null&&
                RenderBridge.FinalTotals(client,foreign.Replace("frames=1004","frames=1000"),false,run)==null&&
                RenderBridge.FinalTotals(row,foreign,false,run)==null&&run.Errors==5,
                "never import errors from mismatched or incomplete telemetry");
            Test(RenderBridge.FinalTotals(client,host.Replace("errors=0","errors=9223372036854775807"),false,run)!=null&&
                run.Errors==long.MaxValue,"terminal errors fit the signed history counter without wrapping");
        }
        static void CheckFlights(string root)
        {
            var start=new DateTime(2026,12,27,23,0,0,DateTimeKind.Utc);
            var a=new Flight{Start=start,End=start,Pid=77,Backend=1,Plan=HordePlan.Decode("horde-2-300-500")};
            var pulse=new HordePulse{State=1,Tick=1,Target=300};
            var x=new RenderSample{Game=2,Host=7,Used=1048576,HasAddress=true,MaxFree=2097152,
                HostPrivate=1024,Frames=170,Horde=pulse,Performance=new FrameSample{Fps10=1190,Low10=740,P99Us=12300}};
            a.Observe(x,start);
            Test(a.Rows.Count==0,"ignore other processes");
            x.Game=77;
            for(int i=0;i<=120;i++){
                x.Used+=10;x.MaxFree-=1;pulse.Tick++;pulse.Live=pulse.Peak=i;pulse.Accepted=pulse.Tries=i;
                a.Observe(x,start.AddSeconds(i));
            }
            Test(a.Rows.Count==90&&a.Rows.First()[0]==31&&a.Rows.Last()[0]==120&&a.Peak==x.Used&&a.Minimum==x.MaxFree,"last 90 seconds and whole-session peaks");
            Test(a.Trend.Count==13&&a.Trend.First()[0]==9&&a.Trend.Last()[0]==120&&a.Trend.Last()[4]==-1,
                "whole-run view keeps real buckets before the last 90 seconds");
            var historical=a.Encode().Split('~')[0];
            Test(Flight.Decode(historical).Encode()==historical&&Flight.Decode(historical).Trend.Count==0,"0.10 histories roundtrip identically");
            var session=new Flight{Start=start,End=start,Pid=55,Backend=1};
            var resource=new RenderSample{Game=55,Host=11,Frames=1,HasAddress=true,Used=1000000000,MaxFree=2000000000,HostPrivate=3800000000};
            for(int k=0;k<=14400;k+=5)
            {
                resource.Created=6000+k*50;resource.Resources=5000+k%60;
                session.Observe(resource,start.AddSeconds(k));
            }
            var decoded=Flight.Decode(session.Encode());
            Test(decoded.Encode()==session.Encode()&&decoded.Trend.Count<=Flight.TrendLimit&&decoded.Stride>=80&&
                decoded.Trend.First()[0]<decoded.Stride&&decoded.Trend.Last()[0]==14400&&decoded.Trend.Last()[4]==5000&&
                decoded.Trend.Last()[5]>700000,"four hours of actual resource counts remain bounded with full duration");
            Test(decoded.ExportTrend().All(r=>r.Length==Flight.TrendColumns.Length),"whole-session CSV shape");
            ExpectStop(()=>Flight.Decode(historical+"~0|0,1,2,3,1,2"),"invalid interval rejected");
            ExpectStop(()=>Flight.Decode(historical+"~10|0,1,2,3,3,2"),"live objects cannot exceed cumulative creations");
            ExpectStop(()=>Flight.Decode(historical+"~10|0,1,2,3,2,3|1,1,2,3,1,4"),"reject duplicate resource buckets");
            Test(a.Incomplete&&a.Rows.Last()[11]==120&&a.Rows.Last()[5]==740&&a.Rows.Last()[6]==12300,"early practice exit is not completion");
            a.Observe(x,start.AddSeconds(132));
            Test(a.Starved&&a.Rows.Last()[11]==-1&&a.Rows.First()[0]>=43,"stale readings leave a gap");
            pulse.Tick++;pulse.Accepted=pulse.Tries=500;pulse.State=3;
            a.Observe(null,start.AddSeconds(132),pulse);
            Test(!a.Incomplete&&!a.Starved&&a.Rows.Last()[1]==x.Used&&a.Rows.Last()[15]==500,"final pulse coalesces without losing address data");
            Test(Flight.Decode(a.Encode()).Encode()==a.Encode()&&a.ExportRows().All(r=>r.Length==Flight.ExportColumns.Length),"roundtrip bounded CSV shape");
            var dense=Flight.Decode(a.Encode());dense.Pool=1;
            Test(dense.Incomplete&&Flight.Decode(dense.Encode()).Api.Contains("待确认"),"requested expansion is not a confirmed result");
            dense.Observe(new RenderSample{Game=dense.Pid,Pool=2},dense.End);
            Test(dense.Pool==2&&Flight.Decode(dense.Encode()).Api.Contains("4 MiB")&&dense.ExportRows().All(r=>r[1].Contains("4 MiB")&&r.Length==26),
                "confirmed capacity persists and old CSV column count retained");
            dense.Pool=3;ExpectStop(()=>Flight.Decode(dense.Encode()),"reject invalid expansion status");
            var manual=Flight.Decode(a.Encode());
            manual.Plan=HordePlan.Decode("horde-1-300-0-c14");manual.Pulse=new HordePulse{Tick=2,State=10,Target=17};
            manual.Seal(0,manual.End,true);
            var roundTrip=Flight.Decode(manual.Encode());
            Test(roundTrip.Status=="手动停止"&&roundTrip.Label.Contains("临死一搏")&&roundTrip.ExportRows().First()[2].Contains("废物场"),
                "guard location and explicit stop in stored session and CSV");
            Test(a.ExportRows(true).First()[3]=="采集中"&&a.ExportRows().First()[3]=="记录中断","distinguish a live export from a recovered checkpoint");
            var step=Flight.Decode(a.Encode());
            step.Plan=HordePlan.Decode("horde-3-300-0");step.Seal(0,step.End,true);
            var stock=Flight.Decode(step.Encode());stock.Backend=0;stock.Peak=2*step.Peak;
            var warning=Flight.Decode(step.Encode());warning.Errors=1;
            Test(step.CanCompare&&!warning.CanCompare&&warning.Counterpart(new[]{stock})==null&&
                stock.Counterpart(new[]{warning})==null&&RenderBridge.FinalResult(0,warning,true)==RenderBridge.RenderWarnings&&
                RenderBridge.FinalResult(0,warning,false)==6&&new[]{3,4,8,9}.All(k=>RenderBridge.FinalResult(k,warning,true)==k),
                "rendering warnings exclude both pairing directions and never override prior failures");
            warning.Seal(0,warning.End,true,false);
            Test(warning.StatsIncomplete&&warning.Errors==1&&warning.Exit==0&&RenderBridge.FinalResult(0,warning,true)==11,
                "missing telemetry has priority over independently observed rendering errors");
            warning.Pulse=null;
            Test(RenderBridge.FinalResult(0,warning,true)==7,"script failure precedes telemetry and rendering warnings");
            warning.WorkshopGap=true;
            Test(RenderBridge.FinalResult(0,warning,true)==10,"Workshop gaps take precedence over renderer warnings");
            var incomplete=Flight.Decode(step.Encode());
            incomplete.Seal(0,incomplete.End,true,false);
            var saved=Flight.Decode(incomplete.Encode());
            Test(saved.StatsIncomplete&&!saved.Finished&&saved.Restored&&saved.Exit==0&&saved.Status=="统计未完整"&&
                saved.Incomplete&&saved.Encode()==incomplete.Encode()&&saved.Rows.Count==step.Rows.Count&&
                saved.ExportRows(true).All(r=>r[3]=="统计未完整"&&r[4]=="0"&&r.Length==Flight.ExportColumns.Length),
                "restored incomplete telemetry retains the checkpoint layout, samples and real exit code");
            Test(saved.Counterpart(new[]{stock})==null&&stock.Counterpart(new[]{saved})==null&&
                RenderBridge.FinalResult(0,saved,true)==11&&RenderBridge.FinalResult(0,saved,false)==6&&
                new[]{3,4,8,9}.All(k=>RenderBridge.FinalResult(k,saved,true)==k),
                "bad telemetry excludes both directions of pairing without hiding earlier failures");
            var ordinary=Flight.Decode(step.Encode());ordinary.Backend=2;ordinary.Plan=null;ordinary.Pulse=null;
            ordinary.Seal(0,ordinary.End,true,false);
            Test(ordinary.StatsIncomplete&&RenderBridge.FinalResult(0,ordinary,true)==11,
                "ordinary Vulkan run with missing stats is not a horde failure");
            var prior=Flight.Decode(step.Encode());
            prior.Seal(0,prior.End,true);
            Test(prior.Encode()==step.Encode()&&prior.Status=="正常退出"&&RenderBridge.FinalResult(0,prior,true)==0&&
                !a.StatsIncomplete&&!a.HasExitCode,"finished histories and pre-exit checkpoints keep their original meaning");
            prior.Seal(0,prior.End,false,false);
            Test(!prior.StatsIncomplete&&prior.Status=="待还原","restore failure takes priority over an incomplete tail");
            prior.Seal(23,prior.End,true,false);
            Test(prior.Finished&&prior.Exit==23&&prior.Status=="异常退出","game exit code has priority over telemetry");
            prior.WorkshopGap=true;prior.Seal(0,prior.End,true,false);
            Test(Flight.Decode(prior.Encode()).Status=="工坊待核对"&&RenderBridge.FinalResult(0,prior,true)==10,
                "workshop failure remains encodable if telemetry also failed");
            var unbridged=Flight.Decode(stock.Encode());unbridged.Seal(0,unbridged.End,true,false);
            Test(unbridged.Encode()==stock.Encode()&&!unbridged.StatsIncomplete,
                "native game does not need a bridge receipt");
            var early=Flight.Decode(incomplete.Encode());early.Pulse=null;
            Test(RenderBridge.FinalResult(0,early,true)==7,"incomplete horde progress retains its own result");
            var partial=Flight.Decode(stock.Encode());partial.WorkshopGap=true;
            var gap=Flight.Decode(partial.Encode());
            Test(gap.Incomplete&&gap.WorkshopGap&&gap.Status=="工坊待核对"&&step.Counterpart(new[]{gap})==null&&
                gap.Counterpart(new[]{step})==null&&gap.ExportRows().First()[3]==gap.Status,"gaps survive import and exclude both comparison directions");
            gap.Pool=2;
            Test(Flight.Decode(gap.Encode()).Pool==2&&Flight.Decode(gap.Encode()).WorkshopGap,"expanded pool with missing Workshop entries");
            var hotel=new Flight{Pid=111,Start=start,End=start,Backend=0,Scene=3,Finished=true,Restored=true,WorkshopGap=true};
            Test(Flight.Decode(hotel.Encode()).Status=="工坊待核对"&&hotel.Pool==0,"no horde needed for a hotel checklist warning");
            hotel.Finished=false;
            ExpectStop(()=>Flight.Decode(hotel.Encode()),"in-progress records cannot assert a final Workshop result");
            hotel.Finished=true;hotel.Scene=0;
            ExpectStop(()=>Flight.Decode(hotel.Encode()),"menu launch never asserts a Workshop result");
            var bigger=Flight.Decode(stock.Encode());bigger.Pool=2;
            Test(step.Counterpart(new[]{bigger})==null,"no comparison across different pool sizes");
            var both=Flight.Decode(bigger.Encode());both.Backend=1;both.Stack=1;
            Test(both.Incomplete&&Flight.Decode(both.Encode()).Stack==1,"pending stack is not a successful trial");
            both.Stack=2;
            Test(!both.Incomplete&&both.Counterpart(new[]{bigger})==null&&Flight.Decode(both.Encode()).Api.Contains("2 MiB")&&
                Flight.Decode(both.Encode()).Encode()==both.Encode(),"stack label and no cross-stack pairing");
            bigger.Stack=2;
            Test(both.Counterpart(new[]{bigger})==bigger,"same stack and pool may be matched");
            both.WorkshopGap=true;
            Test(Flight.Decode(both.Encode()).WorkshopGap&&both.Counterpart(new[]{bigger})==null,"stack sessions preserve Workshop warning");
            both.Stack=0;both.Pool=0;
            ExpectStop(()=>Flight.Decode(both.Encode().Replace(",0,1;",",0,1,2;")),"stack without pool rejected");
            var diff=Flight.Decode(stock.Encode());diff.Plan=HordePlan.Decode("horde-3-420-0");
            var crash=Flight.Decode(stock.Encode());crash.Exit=100;
            Test(step.Counterpart(new[]{diff,crash,step,a})==null&&step.Counterpart(new[]{diff,stock})==stock&&stock.Counterpart(new[]{step})==step,
                "reference requires a successful same-cap stock versus bridge step");
            a.Observe(x,start.AddSeconds(133));
            Test(a.Rows.Last()[11]==-1&&a.Pulse.Peak==120&&!a.Incomplete,"terminal reading is not extended indefinitely");
            ExpectStop(()=>Flight.Decode(a.Encode()+";INVALID"),"reject malformed samples");
            var book=new FlightBook(root);string issue;
            book.Checkpoint(a);
            var loaded=book.List(out issue);
            Test(loaded.Length==1&&!loaded[0].Finished&&issue==""&&loaded[0].Pulse.Accepted==500,"recover a guardian checkpoint");
            var now=start.AddMinutes(5);
            var b=new Flight{Start=now,End=now,Backend=0,Pid=78};
            b.Observe(new RenderSample{Game=78,Used=80000,HasAddress=true,MaxFree=100000},now.AddSeconds(1));
            Test(b.Rows[0].Skip(3).All(n=>n==-1),"no invented FPS or horde counts for native play");
            book=new FlightBook(root);book.Checkpoint(b);b.Seal(100,now.AddSeconds(2),true);
            Test(book.Finish(b)&&book.List(out issue).Length==2&&book.List(out issue)[0].Exit==100&&
                !book.List(out issue)[1].Finished,"keep interrupted and failed sessions together");
            for(int i=1;i<=20;i++){
                b.Start=now.AddMinutes(i);b.Seal(0,b.Start.AddSeconds(2),true);
                if(!new FlightBook(root).Finish(b))throw new Exception("history retention fixture");
            }
            loaded=book.List(out issue);
            Test(loaded.Length==18&&loaded[0].Start==b.Start&&loaded.Last().Start==now.AddMinutes(3),"retain 18 latest completed sessions");
            var log=Path.Combine(Journal.Store(root),"stability.log");
            File.WriteAllText(log,"unknown format",Encoding.ASCII);
            var next=new FlightBook(root);
            Test(!next.Finish(b)&&next.List(out issue).Length==1&&issue!=""&&File.ReadAllText(log)=="unknown format","preserve invalid history and retain a valid pending record");
        }
        static void CheckManagerError(string tests)
        {
            string home=AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            Assert(Library.Ignore.Equals(home,Path.GetFullPath(tests).TrimEnd('\\')),"Dedicated application folder required");
            string note=Path.Combine(home,"L4D2Desk-Data",ManagerFailure.Name);
            Assert(!Exists(note),"No manager errors can be overwritten by a test");
            Exception error=null;
            try{throw new InvalidOperationException(@"private-message D:\private\person\test");}
            catch(Exception e){error=new Exception("also-private",e);}
            Test(ManagerFailure.Record(error,ManagerFailure.Stage.Window),"record a managed failure");
            var text=File.ReadAllText(note);
            Test(text.Contains("InvalidOperationException")&&text.Contains("RenderChecks.CheckManagerError")&&
                text.Contains("0x80131509")&&!text.Contains("private")&&!text.Contains(home),"retain only manager type, code, stage and application method");
            Test(ManagerFailure.Record(error,ManagerFailure.Stage.Background)&&File.ReadAllText(note).Contains("Stage = Background"),
                "the last manager report replaces its own previous copy");
            File.WriteAllText(note,text+"unrelated");
            Test(!ManagerFailure.Record(error,ManagerFailure.Stage.Startup)&&File.ReadAllText(note)==text+"unrelated",
                "keep edited and unrelated error files");
            File.Delete(note);
        }

        static void CheckEvidence(string parent,CrashStamp d)
        {
            var root=Directory.CreateDirectory(Path.Combine(parent,"Exit details")).FullName;
            var code=unchecked((int)0xC0000005);
            var f=new Flight{Pid=d.Pid,Start=d.Utc.AddSeconds(-20),Backend=1};
            var book=new FlightBook(root);
            Test(ExitEvidence.For(f,new[]{d})==null,"a live checkpoint is not a crash");
            f.Seal(code,d.Utc.AddSeconds(1),true);
            Test(CrashStamp.AtExit(new[]{d},f)==d&&CrashStamp.AtExit(new[]{d,d},f)==null,
                "ambiguous or unrelated dumps do not identify the exit");
            var later=new Flight{Pid=d.Pid,Start=f.Start,End=f.End.AddMinutes(3)};
            Test(!d.ValidFor(later)&&!d.ValidFor(new Flight{Pid=f.Pid+1,Start=f.Start,End=f.End})&&
                !d.ValidFor(new Flight{Pid=f.Pid,Start=f.End.AddMinutes(2),End=f.End.AddMinutes(3)}),
                "a dump must be close to the end of the same process");
            var v1=f.Encode();
            var e=f.Evidence=ExitEvidence.For(f,new[]{d});
            e.Inspect("12:30:59.004 connection stopped wait=258 exit=259 serial=12 complete=11\r\n",null);
            Test(e.Fault==ExitEvidence.Link.Timeout&&e.Detail==258&&!e.Renderer.Contains("259"),"timeout does not report a process exit");
            Test(book.Finish(f),"publish crash detail independently");
            string issue;
            var saved=new FlightBook(root).List(out issue).Single();
            var kept=ExitEvidence.For(saved,Array.Empty<CrashStamp>());
            var copy=kept.Summary(saved);
            Test(issue==""&&kept.Dump.SameAs(d)&&kept.Fault==ExitEvidence.Link.Timeout&&
                copy.Contains("client.dll + 0x42")&&copy.Contains("0xC0000005")&&!copy.Contains("test\\")&&!copy.Contains(root),
                "restart with no dump preserves a path-free diagnosis");
            Test(saved.Encode()==v1&&Flight.Decode(saved.Encode()).Exit==code,"v1 remains byte compatible");
            string note=Path.Combine(Journal.Store(root),"stability.exits");
            var text=File.ReadAllText(note);
            Test(text.Length<300&&!text.Contains("\\")&&!text.Contains("serial"),"no raw dump or renderer log stored");
            ExpectStop(()=>ExitEvidence.Unpack(e.Pack().Replace("client.dll",@"other\private.dll"),f),"reject arbitrary module path in saved evidence");
            ExpectStop(()=>ExitEvidence.Unpack(e.Pack(),later),"saved evidence must match a closed session");
            var tid=new ExitEvidence();
            tid.Inspect("12:30:59.004 connection stopped wait=1 exit=3221225477 serial=12 complete=11\r\n","");
            Test(tid.Fault==ExitEvidence.Link.ChildExit&&tid.Renderer.Contains("0xC0000005"),"render child exited before reply");
            tid=new ExitEvidence();
            tid.Inspect("12:30:59.004 x64 host could not start error=5\r\n",null);
            Test(tid.Fault==ExitEvidence.Link.Start&&tid.Detail==5&&tid.Renderer.Contains("访问被拒绝"),"capture host launch failure without a host log");
            tid=new ExitEvidence();
            tid.Inspect(null,"12:30:59.004 device hr=00000000\r\nuntrusted text 12:30:59.004 device hr=80070005\r\n");
            Test(!tid.Present,"ignore successful and embedded log fragments");
            tid.Inspect(null,"12:30:59.004 device hr=80070005\r\n");
            Test(tid.Fault==ExitEvidence.Link.Device&&tid.Detail==0x80070005,"read only a device failure result");
            tid.Inspect(null,"12:30:59.004 failed op=12 hr=8876086c args=1,2,3,4,5,6,7 size=52\r\n");
            Test(tid.Fault==ExitEvidence.Link.Command&&tid.Detail==0x8876086c&&tid.Renderer.Contains("参数无效")&&!tid.Pack().Contains("args"),"no command payload in diagnosis");
            f.Evidence=null;
            var fallback=ExitEvidence.For(f,Array.Empty<CrashStamp>());
            Test(fallback.Dump==null&&fallback.Title(f).Contains("退出码")&&fallback.Title(f).Contains("访问异常"),
                "no dump, report only a code-based clue");
            var gpu=new ExitEvidence{Fault=ExitEvidence.Link.Command,Detail=0x8876017C};
            Test(gpu.Renderer.Contains("显存分配失败")&&gpu.Advice(f).Contains("显存"),"recognize a D3D memory error in the renderer domain");
            f.Exit=unchecked((int)0xC0000017);
            Test(fallback.Advice(f).Contains("没有内存读数"),"no instruction to inspect a missing memory plot");
            f.Exit=unchecked((int)0xC0000135);
            Test(fallback.Title(f).Contains("找不到所需")&&fallback.Advice(f).Contains("渲染自检"),"explain a missing component separately");
            f.Exit=1;
            Test(fallback.Title(f).Contains("未确定")&&fallback.Advice(f).Contains("手动")&&ExitEvidence.Key(f)!=ExitEvidence.Key(saved),
                "do not infer a crash from manual termination or reuse a different exit");
            f.Exit=0;
            Test(ExitEvidence.For(f,Array.Empty<CrashStamp>())==null,"no diagnosis on a clean exit");
            var normal=new Flight{Start=d.Utc.AddMinutes(-1),Pid=d.Pid,Backend=1};
            normal.Seal(0,d.Utc.AddSeconds(10),true);
            Test(ExitEvidence.For(normal,new[]{d})==null,"handled older dump must not taint a clean exit");
            normal.Seal(0,d.Utc.AddSeconds(1),true);
            normal.Evidence=ExitEvidence.For(normal,new[]{d});
            Test(normal.Status=="检测到游戏转储"&&!normal.CanCompare&&
                RenderBridge.FinalResult(0,normal,true)==RenderBridge.DumpFound&&RenderBridge.FinalResult(4,normal,true)==RenderBridge.DumpFound&&
                RenderBridge.FinalResult(9,normal,true)==9,"report a dump without claiming a nonzero exit or hiding an integrity warning");
            Test(new[]{2,3,4,11,12,13,14}.All(RenderBridge.HasDiagnostic)&&
                 !new[]{0,1,5,6,7,8,9,10}.Any(RenderBridge.HasDiagnostic),"surface guardian diagnoses for game or renderer exits only");
            f.Errors=3;
            var countOnly=ExitEvidence.For(f,Array.Empty<CrashStamp>());
            Test(countOnly!=null&&countOnly.Title(f).Contains("渲染")&&countOnly.Summary(f).Contains("渲染错误 3 次")&&
                 !countOnly.Title(f).Contains("崩溃"),"retain a renderer count even without an individual error line");
            f.Errors=0;
            f.Evidence=tid;
            Test(!f.CanCompare,"a renderer incident excludes the session even with zero game exit code");
            f.Evidence=null;
            for(int i=1;i<=FlightBook.Limit;i++)
            {
                f.Start=d.Utc.AddMinutes(i);
                f.Seal(0,f.Start.AddSeconds(1),true);
                if(!new FlightBook(root).Finish(f))throw new Exception("valid session after a crash");
            }
            Test(!File.ReadAllText(note).Contains("client.dll")&&book.List(out issue).All(x=>x.Evidence==null),
                "evict old evidence with the matching session");
            File.WriteAllText(note,"foreign bytes");
            f.Start=f.Start.AddMinutes(1);f.Seal(1,f.Start.AddSeconds(2),true);f.Evidence=tid;
            Test(!new FlightBook(root).Finish(f)&&book.List(out issue).First().Exit==1&&issue!=""&&File.ReadAllText(note)=="foreign bytes",
                "an unreadable evidence file does not erase the primary log or get replaced");
        }
        static void CheckStamps(string root)
        {
            var raw=new byte[512];
            using(var stream=new MemoryStream(raw))
            using(var w=new BinaryWriter(stream))
            {
                w.Write(0x504d444d);w.Write(0xa793);w.Write(3);w.Write(32);w.Write(0);w.Write(1798358400);
                stream.Position=32;
                w.Write(6);w.Write(56);w.Write(80);
                w.Write(4);w.Write(112);w.Write(144);
                w.Write(15);w.Write(12);w.Write(256);
                stream.Position=88;w.Write(0xc0000005u);
                stream.Position=104;w.Write(0x41000042UL);w.Write(2);w.Write(0);w.Write(0UL);w.Write(0UL);
                stream.Position=144;w.Write(1);w.Write(0x41000000UL);w.Write(1024);w.Write(0UL);w.Write(304);
                stream.Position=256;w.Write(12);w.Write(1);w.Write(713);
                stream.Position=304;var title=Encoding.Unicode.GetBytes(@"test\bin\CLIENT.DLL");w.Write(title.Length);w.Write(title);
            }
            var duplicate=(byte[])raw.Clone();
            duplicate[56]=6;duplicate[60]=56;
            var shortPid=(byte[])raw.Clone();
            shortPid[60]=11;
            Test(CrashStamp.ReadHeader(new MemoryStream(duplicate))==null&&CrashStamp.ReadHeader(new MemoryStream(shortPid))==null,
                "ignore ambiguous exception streams and partial PID entries");
            var hit=CrashStamp.ReadHeader(new MemoryStream(raw));
            Test(hit.Pid==713&&hit.Location=="client.dll + 0x42"&&hit.NullRead&&hit.Access==0&&hit.Code==0xc0000005,"read only exception, module and optional PID");
            var file=Path.Combine(root,"left4dead2_crash_20261227000000_1.mdmp");
            File.WriteAllBytes(file,raw);
            File.WriteAllBytes(Path.Combine(root,"left4dead2_crash_20261227000000_2.mdmp"),raw.Take(40).ToArray());
            File.WriteAllBytes(Path.Combine(root,"left4dead2_crash_random.mdmp"),raw);
            var recent=CrashStamp.Recent(root);
            Test(recent.Length==1&&recent[0].SameAs(hit)&&Hash(file)==Hash(raw),"ignore malformed and unrelated dumps without modifying source");
            var sample=new Flight{Pid=713,Start=hit.Utc.AddMinutes(-3),End=hit.Utc,Finished=true,Exit=-1};
            Test(CrashStamp.AtExit(recent,sample)!=null&&
                CrashStamp.AtExit(recent,new Flight{Pid=714,Start=hit.Utc,End=hit.Utc})==null&&
                CrashStamp.AtExit(recent,new Flight{Pid=713,Start=hit.Utc.AddSeconds(8),End=hit.Utc.AddSeconds(11)})==null,
                "matching requires PID and time");
            CheckEvidence(root,hit);
            // Exercise the same post-restore entry as the guardian, without
            // starting a game, writing a real dump or terminating a process.
            string post=Directory.CreateDirectory(Path.Combine(root,"Guardian record")).FullName;
            var dumpPath=Path.Combine(post,Path.GetFileName(file));
            File.WriteAllBytes(dumpPath,raw);
            File.SetLastWriteTimeUtc(dumpPath,hit.Utc);
            var run=new Flight{Pid=713,Start=hit.Utc.AddSeconds(-2),Backend=2};
            run.Seal(unchecked((int)0xC0000005),hit.Utc.AddSeconds(1),true);
            const string timeout="01:02:03.010 connection stopped wait=258 exit=259 serial=3 complete=2\r\n";
            Test(RenderBridge.RecordExit(post,new FlightBook(post),run,timeout,null,true)&&
                run.Evidence?.Dump?.SameAs(hit)==true,"guardian reads the matching game dump with only the client log");
            File.Delete(dumpPath);
            var recovered=new FlightBook(post).List(out var issue).Single();
            Test(issue==""&&recovered.Evidence?.Fault==ExitEvidence.Link.Timeout&&
                recovered.Evidence.Dump.SameAs(hit)&&recovered.Exit==run.Exit&&recovered.Restored,
                "a second reader can display the original incident after the source is gone");
            var clean=new Flight{Pid=713,Start=hit.Utc.AddMinutes(1),Backend=1};
            clean.Seal(0,clean.Start.AddSeconds(1),true);
            Test(RenderBridge.RecordExit(post,new FlightBook(post),clean,timeout,null,false)&&clean.Evidence==null&&
                new FlightBook(post).List(out issue).First().CanCompare,"clean exit ignores stale renderer lines");
            var stock=new Flight{Pid=713,Start=hit.Utc.AddMinutes(2),Backend=0};
            stock.Seal(1,stock.Start.AddSeconds(1),true);
            Test(RenderBridge.RecordExit(post,new FlightBook(post),stock,timeout,null,true)&&stock.Evidence==null,
                "stock runs never inherit an external renderer clue");
            Test(!RenderBridge.RecordExit(post,null,run,timeout,null,true)&&run.Evidence.Fault==ExitEvidence.Link.Timeout,
                "flight book unavailable still permits an immediate diagnosis");
            raw[260]=0;raw[128]=1;
            var other=CrashStamp.ReadHeader(new MemoryStream(raw));
            Test(!other.NullRead&&other.Pid==0&&!other.SameAs(hit)&&CrashStamp.AtExit(new[]{other},new Flight{Start=hit.Utc,End=hit.Utc})==null,
                "unknown PID and different access never imply a match");
            using(var stream=new MemoryStream(raw))
            using(var w=new BinaryWriter(stream))
            {
                stream.Position=88;w.Write(0xc00000fdu);
                stream.Position=304;var title=Encoding.Unicode.GetBytes(@"test\bin\SHADERAPIVK.DLL");w.Write(title.Length);w.Write(title);
            }
            var render=CrashStamp.ReadHeader(new MemoryStream(raw));
            Test(render.Location=="shaderapivk.dll + 0x42"&&render.StackOverflow&&render.Cause=="线程栈溢出"&&
                render.Hint.Contains("渲染")&&!render.CrowdSignature&&!render.NullRead,"render stack exhaustion distinct from client pool");
            render.Module="";Test(render.StackOverflow&&!render.Hint.Contains("渲染"),"unknown module does not imply a rendering failure");
            render.Module="shaderapivk.dll";render.Code=0xc0000005;
            Test(!render.StackOverflow&&!render.Hint.Contains("耗尽"),"rendering access violation alone does not imply stack or pool exhaustion");
        }
        static byte[] MockPackage(string member,bool x64)
        {
            var tar=new byte[4096];
            // An unrelated entry exercises padding. Only bytes are tested; no binary is executed.
            Encoding.ASCII.GetBytes("../ignored").CopyTo(tar,0);
            Encoding.ASCII.GetBytes("00000000001").CopyTo(tar,124);
            Encoding.ASCII.GetBytes(member).CopyTo(tar,1024);
            Encoding.ASCII.GetBytes("00000002000").CopyTo(tar,1024+124);
            int m=1536,pe=m+128;
            tar[m]=77;tar[m+1]=90;tar[m+60]=128;
            tar[pe]=80;tar[pe+1]=69;tar[pe+4]=(byte)(x64?0x64:0x4c);tar[pe+5]=(byte)(x64?0x86:1);
            tar[pe+23]=32;tar[pe+24]=0xb;tar[pe+25]=2;
            using(var output=new MemoryStream())
            {
                using(var zip=new System.IO.Compression.GZipStream(output,System.IO.Compression.CompressionMode.Compress,true))
                    zip.Write(tar,0,tar.Length);
                return output.ToArray();
            }
        }
        static void MakeTextures(string file,uint version,bool single=false)
        {
            using(var blob=new MemoryStream())
            using(var index=new MemoryStream())
            using(var tree=new BinaryWriter(index))
            {
                tree.Write(Encoding.ASCII.GetBytes("vtf\0materials/model\0"));
                for(int i=0;i<12;++i)
                {
                    var bytes=new byte[256+i];
                    using(var w=new BinaryWriter(new MemoryStream(bytes)))
                    {
                        w.Write(0x00465456);w.Write(7);w.Write(5);w.Write(80);
                        w.Write((ushort)(i==0?4096:512));w.Write((ushort)(i==2?2048:512));w.Write(0);w.Write((ushort)(i==1?3:1));
                    }
                    if(i==3)bytes[0]=0;
                    if(i==4)bytes[12]=0;
                    if(i==5)bytes[4]=8;
                    if(i==6)bytes[24]=0;
                    if(i==7)bytes[17]=0;
                    int preload=i==1?bytes.Length:i==0?9:0;
                    bool split=!single&&(i==2||i==8);
                    tree.Write(Encoding.ASCII.GetBytes("pic"+i+"\0"));
                    tree.Write(0);tree.Write((ushort)preload);tree.Write((ushort)(split?(i==2?0:1):0x7fff));
                    tree.Write(split?0:(int)blob.Position);tree.Write(bytes.Length-preload);tree.Write((ushort)0xffff);
                    tree.Write(bytes,0,preload);
                    if(!split)blob.Write(bytes,preload,bytes.Length-preload);
                    if(split&&i==2)File.WriteAllBytes(file.Replace("_dir.vpk","_000.vpk"),bytes);
                }
                tree.Write(new byte[3]);tree.Flush();
                using(var writer=new BinaryWriter(File.Open(file,FileMode.CreateNew)))
                {
                    writer.Write(0x55aa1234);writer.Write(version);writer.Write((uint)index.Length);
                    if(version==2){writer.Write((uint)blob.Length);writer.Write(new byte[12]);}
                    writer.Write(index.ToArray());writer.Write(blob.ToArray());
                }
            }
        }
        static void CheckTextureChanges(string root)
        {
            Directory.CreateDirectory(Path.Combine(root,AddonsDir,"workshop"));
            File.WriteAllBytes(Path.Combine(root,"left4dead2.exe"),GameStack.Fixture());
            File.WriteAllText(Path.Combine(root,@"left4dead2\gameinfo.txt"),"fixture");
            string list=Path.Combine(root,Checklist);
            File.WriteAllText(list,"\"AddonList\"\r\n{\r\n\t\"workshop/7799001.vpk\" \"1\"\r\n\t\"workshop/7799002.vpk\" \"1\"\r\n\t\"workshop/7799003.vpk\" \"0\"\r\n\t\"local.vpk\" \"1\"\r\n}\r\n",Encoding.ASCII);
            var files=new[]{@"workshop\7799001.vpk",@"workshop\7799002.vpk",@"workshop\7799003.vpk","local.vpk"}.Select(key=>Path.Combine(root,AddonsDir+key)).ToArray();
            for(int i=0;i<files.Length;++i)MakeTextures(files[i],i==0?1u:2u,true);
            string before=Hash(list);var originals=files.Select(x=>Hash(x)).ToArray();
            var token=System.Threading.CancellationToken.None;
            var scan=Library.Scan(root,s=>{},token);
            var rows=TextureReview.Read(scan,token);
            var choices=rows.Where(x=>x.CanDisable&&x.Ultra==1).ToDictionary(x=>x.Source.SwitchKey,x=>false,Library.Ignore);
            Test(rows.Length==4&&choices.Count==2&&rows.Single(x=>x.Source.AddonKey=="local.vpk").CanDisable==false,
                "audit keeps disabled and untracked local packs visible but not selectable");
            var plan=BatchChanges.Build(scan,choices,"贴图排查",token);
            Test(plan.Changes.Count==1&&Hash(list)==before,"texture selection produces one read-only preview");
            Journal.Apply(plan);
            var after=TextureReview.Read(Library.Scan(root,s=>{},token),token);
            Test(after.Length==4&&after.All(x=>x.Source.Enabled==(x.Source.AddonKey=="local.vpk")&&!x.CanDisable),
                "one journal action disables chosen textures without touching unmanaged VPK");
            Journal.Undo(root,Journal.History(root).First().Id);
            Test(Hash(list)==before&&files.Select(x=>Hash(x)).SequenceEqual(originals),"single undo restores list, VPK bytes untouched");
        }
        static void CheckTools(string root)
        {
            CheckTextureChanges(Path.Combine(root,"texture-batch"));
            var work=Path.Combine(root,"diagnostics");
            Directory.CreateDirectory(work);
            foreach(uint version in new uint[]{1,2})
            {
                string key="texture"+version+"_dir.vpk",file=Path.Combine(work,key);
                MakeTextures(file,version);
                var scan=new ScanResult{Root=work};
                var item=new Entry{Title="pack",Path=file,Stamp=Stamp(file),AddonKey=key,Enabled=true,
                    SwitchKey="v:"+key,SwitchState=true,ActionName="停用"};
                scan.Items.Add(item);
                var row=TextureReview.Read(scan,System.Threading.CancellationToken.None).Single();
                Test(row.Problem==""&&row.CanDisable&&row.High==2&&row.Ultra==1&&row.Animations==1&&row.Longest==4096,
                    "VPK "+version+" preload spanning payload, embedded and split textures");
                Test(row.Count==12&&row.Unknown==6&&row.Bytes==12*256+66&&row.Largest.Count==8&&
                    row.Largest[0].Member=="materials/model/pic11.vtf","bounded top list and corrupt or missing dimensions");
                item.Enabled=null;Test(!row.CanDisable,"unconfirmed state stays read-only");
                item.Stamp="changed";
                var conflict=TextureReview.Read(scan,System.Threading.CancellationToken.None).Single();
                Test(conflict.Problem!=""&&conflict.Bytes==0&&!conflict.CanDisable,"stale inventory ignored");
                bool cancelled=false;
                try{TextureReview.Read(scan,new System.Threading.CancellationToken(true));}
                catch(OperationCanceledException){cancelled=true;}
                Test(cancelled,"texture audit cancellation");
            }
            const string line="10:03:00.000 session frames=1000 us=5000000 wait=3000000 syncs=6455 slow=66 stalls=30 size=1920x1080 changes=0\r\n";
            var full=FrameTotals.Parse("incomplete\n"+line+"session frames=4");
            Test(full!=null&&full.Frames==1000&&full.Us==5000000&&full.Wait==3000000,"only complete cumulative counters");
            Test(FrameTotals.Parse(line.Replace("wait=3000000","wait=5300000"))==null&&
                 FrameTotals.Parse(line.Replace("stalls=30","stalls=88"))==null&&
                 FrameTotals.Parse(line.Replace("1920x","0x"))==null,"inconsistent counters rejected");
            var prior=FrameTotals.Parse("session frames=400 us=3000000 wait=2000000 syncs=3455 slow=16 stalls=5 size=1920x1080 changes=0\n");
            var r=new RenderRun{Total=full.Since(prior),Scene=2,Vulkan=true,End=DateTime.UtcNow};
            Test(r.Valid&&r.Fps==300&&r.Total.Slow==50&&r.Batches==5&&r.Total.Wait==1000000,"segment exact delta");
            Test(prior.Since(full)==null&&full.Since(full)==null,"rollback and stale sample rejected");
            Func<long,RenderSample> snapshot=second=>new RenderSample{Game=7,Host=11,Vulkan=true,Performance=new FrameSample(),
                HasAddress=true,Used=second*100,MaxFree=100000-second,
                Total=new FrameTotals{Frames=300*second,Us=1000000*second,Wait=200000*second,Syncs=2100*second,
                    Width=1920,Height=1080}};
            // A timer tick reports focus independently of the slower render samples.
            Func<RunSampler,long,long,bool> advance=(timer,sec,ms)=>{
                for(long t=ms-875;t<=ms;t+=125)timer.Focus(true,t);
                return timer.Advance(snapshot(sec),ms);
            };
            Action<RunSampler,long,long> focusFor=(timer,from,to)=>{
                for(long t=from;t<=to;t+=125)timer.Focus(true,t);
            };
            var packSample=snapshot(1);
            packSample.Materials="8:"+new string('D',64);
            var withPack=new RunSampler(packSample,0,0);
            Test(withPack.Record.Materials==packSample.Materials,"marked interval carries verified material setting");
            withPack.Advance(snapshot(2),1000);
            var resumed=snapshot(3);resumed.Materials=packSample.Materials;
            withPack.Advance(resumed,2000);
            Test(withPack.Record.Materials==MaterialMount.NotListed,"changed material state is not rated even if switched back");
            var timed=new RunSampler(snapshot(10),30,1234);
            Test(!timed.Advance(snapshot(21),12234)&&timed.Waiting,"background never starts a timed capture");
            timed.Focus(true,12500);
            Test(!timed.Advance(snapshot(22),12500)&&timed.Waiting,"first fresh foreground counters become the baseline");
            focusFor(timed,12625,16500);
            Test(!timed.Advance(snapshot(26),16500)&&timed.Waiting,"allow user to return to game");
            var paused=snapshot(28);paused.Performance=null;
            focusFor(timed,16625,18500);
            Test(!timed.Advance(paused,18500)&&timed.Waiting,"no countdown completion while device is stale");
            Test(!advance(timed,29,19500)&&!timed.Waiting&&timed.Elapsed==0,"begin on a fresh counter after delay");
            focusFor(timed,19625,47500);
            Test(!advance(timed,58,48500)&&timed.Elapsed==29000000,"remain active for configured time");
            Test(advance(timed,59,49500)&&timed.Elapsed==30000000&&timed.Record.Fps==300&&
                timed.Record.Peak==5900&&timed.Record.Minimum==99941&&timed.Record.Samples==3,"automatic capture excludes preparation");
            Test(!timed.Advance(snapshot(61),51500)&&timed.Elapsed==30000000,"automatic save signal is one-shot, retry retains original range");
            var switched=snapshot(65);switched.Host=7;
            Test(timed.Ended(switched)&&timed.Ended(new RenderSample())&&!timed.Advance(switched,55500),"no cross-session fragments");
            var manual=new RunSampler(snapshot(1),0,0);
            manual.Focus(false,5000);
            Test(!manual.Advance(snapshot(90),89000)&&manual.Elapsed==89000000,"manual capture does not stop automatically");
            var longer=new RunSampler(snapshot(1),60,0);
            longer.Focus(true,0);longer.Advance(snapshot(1),0);
            focusFor(longer,125,5000);
            Test(!longer.Advance(snapshot(6),5000)&&!longer.Waiting,"60 second capture armed");
            focusFor(longer,5125,25000);longer.Advance(snapshot(26),25000);
            longer.Focus(false,25125);
            var idle=snapshot(160);idle.Used=3000000;idle.Total.Stalls=idle.Total.Slow=10;
            Test(!longer.Advance(idle,159000)&&longer.Waiting&&longer.Elapsed==20000000&&longer.Record.Peak==2600,"focus loss excludes background and preserves prior sample");
            longer.Focus(true,160000);longer.Advance(snapshot(161),160000);
            focusFor(longer,160125,164000);
            Test(!longer.Advance(snapshot(165),164000)&&longer.Waiting,"repeat warmup when resuming");
            focusFor(longer,164125,165000);longer.Advance(snapshot(166),165000);
            focusFor(longer,165125,205000);
            Test(longer.Advance(snapshot(206),205000)&&longer.Elapsed==60000000&&longer.Record.Total.Frames==18000&&
                longer.Record.Total.Wait==12000000&&longer.Record.Total.Stalls==0&&longer.Record.Total.Syncs==126000&&
                longer.Record.Peak==20600&&longer.Record.Minimum==99794&&longer.Record.Samples==4,"60 second mode adds confirmed ranges only");
            var missed=new RunSampler(snapshot(1),30,0);
            missed.Focus(true,0);missed.Advance(snapshot(1),0);
            focusFor(missed,125,5000);missed.Advance(snapshot(6),5000);
            missed.Focus(true,9000);
            Test(!missed.Advance(snapshot(10),9000)&&missed.Waiting&&missed.Elapsed==0,"unknown foreground after a polling gap requires new baseline");
            Test(!new RenderSample().Tight&&snapshot(1).Tight&&
                !new RenderSample{HasAddress=true,Used=1L<<30,MaxFree=64L<<20}.Tight&&
                new RenderSample{HasAddress=true,Used=4000000000,MaxFree=96L<<20}.Tight,"address pressure and unknown samples");
            ExpectStop(()=>new RunSampler(snapshot(1),99,0),"reject unknown sampling mode");
            r.Observe(new RenderSample{Game=10,Host=11,Used=120,MaxFree=99,HostPrivate=300,HasAddress=true});
            r.Observe(new RenderSample{Game=10,Host=11,Used=180,MaxFree=73,HostPrivate=200,HasAddress=true});
            Test(r.Samples==2&&r.Peak==180&&r.Minimum==73&&r.Private==300,"peak samples and lowest contiguous block");
            Test(RenderRuns.ReadAll(work).Length==0,"no fabricated previous runs");
            for(int i=0;i<RenderRuns.Limit+2;++i){r.End=r.End.AddSeconds(1);RenderRuns.Add(work,r);}
            var stored=RenderRuns.ReadAll(work);
            Test(stored.Length==RenderRuns.Limit&&stored.First().Line()==r.Line()&&stored.Last().End==r.End.AddSeconds(1-RenderRuns.Limit),
                "bounded atomic run retention, newest first");
            var quick=RenderRun.Decode(r.Line());quick.Scene=3;
            Test(RenderRun.Decode(quick.Line()).Kind=="旅馆快测","distinct hotel quick test record");
            var expandedRun=RenderRun.Decode(quick.Line());expandedRun.Pool=2;
            Test(RenderRun.Decode(expandedRun.Line()).Api.Contains("4 MiB")&&RenderRun.Decode(expandedRun.Line()).Line()==expandedRun.Line(),
                "bridge comparisons include verified pool status");
            expandedRun.Stack=2;
            Test(RenderRun.Decode(expandedRun.Line()).Stack==2&&RenderRun.Decode(expandedRun.Line()).Line()==expandedRun.Line()&&
                RenderRun.Decode(quick.Line()+",2,0")==null&&RenderRun.Decode(quick.Line()+",2,3")==null&&
                RenderRun.Decode(quick.Line()+",0,1")==null,"strict stack validation in frame comparison records");
            quick.Scene=4;Test(!quick.Valid,"unknown scene rejected");
            CheckRunContext(work,r);
            var dest=RenderRuns.Location(work);
            Test(File.ReadAllText(dest).IndexOf(work,StringComparison.OrdinalIgnoreCase)<0&&RenderRun.Decode(r.Line()+",3")==null,"numeric record only");
            File.WriteAllText(dest,"unknown");
            ExpectStop(()=>RenderRuns.Add(work,r),"refuse to overwrite non-history data");
            Test(File.ReadAllText(dest)=="unknown","damaged history preserved");
        }
        static void CheckProcessorHint()
        {
            var trend=new ProcessorTrend();
            long now=1000;
            int pid=1;
            Action<int,double> take=(fps,rate)=>{
                now+=1500;
                trend.Observe(new RenderSample{
                    Game=pid,Host=2,Total=new FrameTotals{Us=now*1000},
                    Performance=new FrameSample{Fps10=fps*10,FrameUs=1000000/fps,Frames=fps*5}
                },now,rate);
            };
            for(int i=0;i<4;i++)take(28,22);
            Test(!trend.Seen,"no processor warning without a faster baseline in this launch");
            take(120,162);
            for(int i=0;i<4;i++){take(29,145);take(90,25);take(31,double.NaN);}
            Test(!trend.Seen,"require both indicators and a valid processor sample");
            take(28,22);take(29,23);trend.Break();
            take(31,20);take(33,21);now+=5000;
            take(26,22);take(28,23);
            Test(!trend.Seen,"unobserved intervals and focus changes break a series");
            pid++;take(32,20);take(34,26);take(33,20);take(32,20);
            Test(!trend.Seen,"no baseline inherited from another game");
            take(60,125);take(38,32);take(31,23);take(27,21);
            Test(trend.Seen,"sustained low FPS and processor readings after a healthy baseline");
            var missing=new ProcessorTrend();
            var repeated=new RenderSample{Game=1,Host=2,Total=new FrameTotals{Us=1},
                Performance=new FrameSample{Fps10=600,FrameUs=16667,Frames=300}};
            missing.Observe(repeated,1000,152);
            repeated.Performance=new FrameSample{Fps10=300,FrameUs=33333,Frames=150};
            for(int i=0;i<8;i++)missing.Observe(repeated,2500+i*1500,20);
            repeated.Performance.Frames=4;
            for(int i=0;i<8;i++){repeated.Total.Us+=1500000;missing.Observe(repeated,14500+i*1500,19);}
            Test(!missing.Seen,"stale and partial windows never trigger a decline");
        }
        static void CheckCaps()
        {
            foreach(int rate in RenderBridge.FrameLimits)
            {
                var args=("desk --desk-render game menu --hd"+RenderBridge.LimitArgument(rate)).Split(' ');
                Test(RenderBridge.ReadLimit(ref args)==rate&&args.Length==5&&args.Last()=="--hd","specific launch limit round trips "+rate);
                var quick=RenderBridge.BuildArgs(true,true,true,false,null,true,true,rate);
                var native=RenderBridge.BuildArgs(false,false,false,true,null,false,false,rate);
                Test(quick.Contains("-desk-vulkan")&&quick.Contains("-desk-hd")&&quick.Contains(" +map c1m1_hotel")&&
                    quick.EndsWith(" +quit")&&native.StartsWith("-insecure ")&&!native.Contains("-vulkan"),"stock and Vulkan cap isolation "+rate);
                string arg=" +fps_max "+rate;
                Test(rate==0?!quick.Contains("fps_max")&&!native.Contains("fps_max"):
                    quick.Contains(arg+" +sv_lan 1")&&native.EndsWith(arg)&&!quick.Contains("wait 9000"),"cap is explicit only and menu wait adapts "+rate);
            }
            var warm=RenderBridge.BuildArgs(true,false,true,false,null,false,false,60,true);
            Test(warm.StartsWith("-insecure -windowed -vulkan -novid -desk-warmup +fps_max 60 +sv_lan 1")&&
                !warm.Contains("-desk-hd")&&!warm.Contains("-desk-vulkan")&&warm.EndsWith(" +quit"),
                "texture warmup follows the native external route and does not change the cap");
            Test(!RenderBridge.BuildArgs(false,false,false,false,null).Contains("warmup"),"warmup starts unchecked");
            ExpectStop(()=>RenderBridge.BuildArgs(false,true,false,false,null,false,false,60,true),"no Vulkan warmup");
            ExpectStop(()=>RenderBridge.BuildArgs(false,false,false,true,null,false,false,0,true),"no stock warmup");
            ExpectStop(()=>RenderBridge.BuildArgs(false,false,false,false,null,false,true,120,true),"no competing texture strategies");
            ExpectStop(()=>RenderBridge.LimitArgument(61),"only rates offered in the list");
            ExpectStop(()=>RenderBridge.Arguments(false,false,false,-1),"negative rate rejected");
            foreach(string item in new[]{"--fps=60 +quit","--fps=060","--fps=0","--fps=90.5","--fps=61","--fps="})
            {
                var args=new[]{"desk","--desk-render","game","menu",item};
                ExpectStop(()=>RenderBridge.ReadLimit(ref args),"reject malformed frame cap "+item);
            }
        }
        static void CheckRunContext(string folder,RenderRun source)
        {
            var first=RenderRun.Decode(source.Line());
            Test(!first.Matches(source),"old clips without a cap or source are never rated");
            var invalid=RenderRun.Decode(first.Line());
            invalid.RequestedLimit=75;
            Test(!invalid.Valid,"unlisted caps are never saved as context");
            invalid.RequestedLimit=60;invalid.Capture=2;invalid.Scene=3;
            Test(!invalid.Valid,"whole launch cannot claim a foreground clip");
            first.RequestedLimit=60;first.Capture=2;first.End=first.End.AddSeconds(1);
            var second=RenderRun.Decode(first.Line());
            second.RequestedLimit=60;second.Capture=2;second.Vulkan=!first.Vulkan;second.End=first.End.AddSeconds(1);
            var faster=RenderRun.Decode(source.Line());faster.RequestedLimit=120;faster.Capture=2;
            Test(!first.Matches(faster)&&first.Matches(second)&&RenderRun.Reference(new[]{first,faster,first,second})==3,"prefer matching cap and opposite backend");
            var interrupted=RenderRun.Decode(first.Line());interrupted.Scene=0;
            var reloaded=RenderRun.Decode(first.Line());
            Test(RenderRun.SavedClip(new[]{interrupted,second,reloaded},first)==reloaded&&
                RenderRun.SavedClip(new[]{interrupted,second},first)==null&&
                RenderRun.SavedClip(new[]{first,reloaded},first)==null&&
                RenderRun.SavedClip(new[]{interrupted},interrupted)==null,"locate a unique saved clip after an entire session is appended");
            Test(RenderRun.Reference(new[]{faster,first,second},1)==2&&RenderRun.Reference(new[]{second,first},1)==0&&
                RenderRun.Reference(new[]{faster,first},1)==0&&RenderRun.Reference(new[]{second},-1)==0,"find the best other row for an explicitly selected clip");
            faster.RequestedLimit=60;faster.Capture=1;
            Test(!first.Matches(faster),"manual and foreground capture are distinct");
            faster.Capture=2;faster.Total.Changes=1;
            Test(!first.Matches(faster),"avoid resolution changes when choosing a reference");
            RenderRuns.Add(folder,first);RenderRuns.Add(folder,second);
            var stored=RenderRuns.ReadAll(folder);
            Test(stored[0].RequestedLimit==60&&stored[1].Capture==2&&stored[0].Matches(stored[1])&&
                stored[2].RequestedLimit==-1&&stored[2].Capture==0,"context loads by exact record only");
            var file=RenderRuns.Location(folder);
            Test(File.ReadAllLines(file).Skip(1).All(s=>RenderRun.Decode(s)!=null),"legacy rows remain readable without context");
            var context=Path.Combine(Path.GetDirectoryName(file),"render-context.log");
            Test(File.Exists(context)&&new FileInfo(context).Length<4096,"small bounded launch context");
            Test(File.ReadLines(context).First()=="L4D2Desk.RunContext/1","retain v1 when no session uses hints");
            var warm=RenderRun.Decode(first.Line());
            warm.End=second.End.AddSeconds(1);
            warm.RequestedLimit=60;warm.Capture=2;warm.Vulkan=false;warm.Texture=default(TextureStatus);
            warm.Warmup=true;
            Test(warm.Valid&&!warm.Matches(first),"keep mixed warmup settings unrated");
            var control=RenderRun.Decode(warm.Line());
            control.RequestedLimit=60;control.Capture=2;
            var another=RenderRun.Decode(warm.Line());
            another.RequestedLimit=60;another.Capture=2;another.Warmup=true;
            var vkControl=RenderRun.Decode(warm.Line());
            vkControl.RequestedLimit=60;vkControl.Capture=2;vkControl.Vulkan=true;
            Test(warm.WarmupPair(control)&&control.WarmupPair(warm)&&!warm.WarmupPair(vkControl)&&
                !warm.Matches(control)&&!warm.WarmupPair(null)&&!warm.WarmupPair(another),"only one changed option");
            Test(RenderRun.Reference(new[]{warm,vkControl,another,control})==3&&
                 RenderRun.Reference(new[]{control,warm,vkControl})==2&&
                 RenderRun.Reference(new[]{vkControl,warm,control},2)==0,"prefer a meaningful warmup control without losing backend pairs");
            control.RequestedLimit=120;
            Test(!warm.WarmupPair(control)&&RenderRun.Reference(new[]{warm,control,another})==2,"never pair a different frame limit as a warmup control");
            warm.Vulkan=true;Test(!warm.Valid,"a Vulkan row cannot claim warmup");
            warm.Vulkan=false;warm.Texture.Mode=1;Test(!warm.Valid,"warmup excludes demand paging");
            warm.Texture=default(TextureStatus);
            RenderRuns.Add(folder,warm);
            var marked=RenderRuns.ReadAll(folder);
            Test(marked[0].Warmup&&!marked[1].Warmup&&marked[1].RequestedLimit==60&&marked[0].Capture==2&&
                 File.ReadLines(context).First()=="L4D2Desk.RunContext/2"&&marked[0].Line()==warm.Line(),
                 "v2 companion preserves both preferences without changing the primary records");
            // Same count alone is insufficient. The digest binds the actual references.
            var tag="12:"+new string('B',64);
            warm.Materials=tag;
            control.RequestedLimit=60;
            Test(!warm.WarmupPair(control),"a different material set is not a warmup control");
            control.Materials=tag;vkControl.Materials=tag;
            Test(warm.WarmupPair(control)&&control.Matches(vkControl),"same references permit comparable runs");
            vkControl.Materials="12:"+new string('A',64);
            Test(!control.Matches(vkControl),"equal reference counts do not imply equal packs");
            vkControl.Materials=control.Materials="-4";
            Test(!control.Matches(vkControl),"unverified material activation is never rated");
            control.Materials="12:bad";
            Test(!control.Valid,"malformed material identity is invalid");
            var companion=Path.Combine(folder,"lookup");
            Directory.CreateDirectory(companion);
            RenderRuns.Add(companion,warm);
            var loaded=RenderRuns.ReadAll(companion).Single();
            Test(loaded.Warmup&&loaded.Materials==tag&&loaded.Line()==warm.Line(),"v3 keeps warmup and exact lookup tag");
            string markedFile=Path.Combine(Path.GetDirectoryName(RenderRuns.Location(companion)),"render-context.log");
            string rawTag=File.ReadAllText(markedFile);
            File.WriteAllText(markedFile,rawTag.Replace(tag,"12:bad"),Encoding.ASCII);
            loaded=RenderRuns.ReadAll(companion).Single();
            Test(loaded.Materials==""&&loaded.RequestedLimit<0&&!loaded.Warmup,"failed v3 metadata cannot label a primary row");
            warm.Materials="";
            var mapDir=Path.Combine(folder,"chosen");
            Directory.CreateDirectory(mapDir);
            var map=RenderRun.Decode(first.Line());
            map.Scene=1;map.StartMap="river_2";map.RequestedLimit=60;map.Materials=tag;
            RenderRuns.Add(mapDir,map);
            var savedMap=RenderRuns.ReadAll(mapDir).Single();
            var sidecar=Path.Combine(Path.GetDirectoryName(RenderRuns.Location(mapDir)),"render-context.log");
            Test(savedMap.Kind=="river_2"&&savedMap.Materials==tag&&savedMap.Matches(map)&&
                File.ReadLines(sidecar).First()=="L4D2Desk.RunContext/4"&&savedMap.Line()==map.Line(),
                "v4 persists only map ID alongside launch context and retains legacy frame rows");
            map.StartMap="river_1";
            Test(!savedMap.Matches(map),"different maps cannot be rated as equivalent");
            map.StartMap="";
            Test(!savedMap.Matches(map)&&!map.Matches(savedMap),"unlabelled old launches are not rated as the selected map");
            map.StartMap="river_2;quit";
            Test(!map.Valid,"map IDs reject command separators");
            File.WriteAllText(sidecar,File.ReadAllText(sidecar).Replace("river_2",map.StartMap),Encoding.ASCII);
            Test(RenderRuns.ReadAll(mapDir).Single().StartMap=="","invalid map context never discards or relabels a performance record");
            string savedContext=File.ReadAllText(context);
            File.WriteAllText(context,savedContext+",2",Encoding.ASCII);
            Test(RenderRuns.ReadAll(folder).All(x=>!x.Warmup&&x.RequestedLimit<0),"malformed v2 cannot tag a different run");
            File.WriteAllText(context,savedContext,Encoding.ASCII);
            byte[] before=File.ReadAllBytes(file);
            var lines=File.ReadAllLines(file);
            lines[lines.Length-1]=lines[1];
            File.WriteAllText(file,string.Join("\n",lines),Encoding.ASCII);
            var duplicates=RenderRuns.ReadAll(folder);
            Test(duplicates[0].RequestedLimit<0&&duplicates.Last().RequestedLimit<0&&duplicates[1].RequestedLimit==60,
                "ambiguous duplicate rows do not inherit one another's context");
            File.WriteAllBytes(file,before);
            File.WriteAllText(context,"foreign");
            Test(RenderRuns.ReadAll(folder).All(v=>v.RequestedLimit<0&&v.Capture==0),"damaged companion loses no primary data");
            second.End=warm.End.AddSeconds(1);
            RenderRuns.Add(folder,second);
            Test(File.ReadAllText(context)=="foreign"&&RenderRuns.ReadAll(folder)[0].End==second.End,"preserve unknown companion while committing primary log");
        }
        static int Main(string[] args)
        {
            try{
                Console.OutputEncoding=new UTF8Encoding(false);
                CheckFinalTotals();CheckCaps();CheckProcessorHint();
                const string perf="23:59:59.888 perf n=452 fps10=1804 low10=913 us=5542 p99=9057 sync=1364 swap=260 batches10=169 saved=482 uploads=178\r\n";
                var metrics=FrameSample.Parse("partial\n"+perf+"00:00:01.500 perf n=81",TimeSpan.FromSeconds(2));
                Test(metrics!=null&&metrics.Frames==452&&metrics.Fps10==1804&&metrics.Low10==913&&metrics.P99Us==9057&&
                    metrics.PresentUs==260&&metrics.WaitUs==1364&&metrics.Batches10==169&&metrics.Uploads==178,"timing fields, partial tail, midnight");
                Test(FrameSample.Parse(perf,TimeSpan.FromSeconds(9))==null,"stale performance hidden");
                Test(FrameSample.Parse(perf.Replace("n=452","n=99")).Low10==0,"no low FPS estimate below 100 intervals");
                Test(FrameSample.Parse(perf+"00:00:01.004 perf-reset\r\n")==null,"discard results on reset");
                Test(FrameSample.Parse(perf.Replace("fps10=1804","fps10=12345678901234567890"))==null&&
                     FrameSample.Parse(perf.Replace("swap=260","swap=2000"))==null,"bad samples rejected");
                string root=Path.GetFullPath(Path.Combine(args[0],"Render fixture"));
                Assert(root.StartsWith(Path.Combine(Environment.CurrentDirectory,"Scratch 临时")+"\\",StringComparison.OrdinalIgnoreCase)
                  && !Exists(root),"Exclusive test path required");
                Directory.CreateDirectory(Path.Combine(root,"left4dead2"));
                Directory.CreateDirectory(Path.Combine(root,"bin"));
                File.WriteAllBytes(Path.Combine(root,"left4dead2.exe"),GameStack.Fixture());
                File.WriteAllText(Path.Combine(root,@"left4dead2\gameinfo.txt"),"test");
                var b=new RenderBridge(root);
                byte[] original=Encoding.ASCII.GetBytes("DESK STOCK");
                File.WriteAllBytes(b.Engine,original);
                var neighbor=Path.Combine(b.Bin,"unrelated.dll");
                File.WriteAllText(neighbor,"keep");
                Test(!b.Pending&&b.Check()=="","known renderer");
                string list=Path.Combine(root,Checklist);
                Test(!Exists(list)&&!RenderBridge.WorkshopGap(RenderBridge.EnabledWorkshop(root),root),"no checklist on fresh install");
                string wp="\"AddonList\" { \"workshop\\12.vpk\" \"1\" \"workshop\\23.vpk\" \"0\" \"local.vpk\" \"1\" }";
                File.WriteAllText(list,wp,Encoding.ASCII);
                var before=RenderBridge.EnabledWorkshop(root);
                Test(before!=null&&before.Length==1&&!RenderBridge.WorkshopGap(before,root),"track only enabled Workshop entries");
                File.WriteAllText(list,"\"AddonList\" { \"new.vpk\" \"1\" \"workshop/12.VPK\" \"1\" }",Encoding.ASCII);
                Test(!RenderBridge.WorkshopGap(before,root),"accept rewritten slashes, reordering and new local packages");
                File.WriteAllText(list,wp.Replace("12.vpk","34.vpk"),Encoding.ASCII);
                Test(RenderBridge.WorkshopGap(before,root),"matching workshop counts alone do not prove the set");
                File.WriteAllText(list,"\"AddonList\" { \"workshop/12.vpk\" \"0\" }",Encoding.ASCII);
                Test(RenderBridge.WorkshopGap(before,root),"a disabled entry cannot stand in for a mounted addon");
                File.WriteAllText(list,"incomplete",Encoding.ASCII);
                Test(RenderBridge.WorkshopGap(before,root)&&RenderBridge.WorkshopGap(RenderBridge.EnabledWorkshop(root),root),"mark unreadable checklists without editing them");
                File.Delete(list);
                Test(RenderBridge.WorkshopGap(before,root),"lost checklist after a workshop run");
                CheckMapStart(root,b,list,wp);
                Test(RenderBridge.BuildArgs(true,false,true,true,null)=="-insecure -windowed -novid +sv_lan 1 +wait 9000 +map c1m1_hotel +wait 9000 +quit","native hotel waits before and after, preserving frame cap");
                CheckHorde(root,b);
                CheckStreaming();
            CheckFlights(root);
                CheckStamps(root);
                CheckManagerError(args[0]);
                string acf=Path.Combine(root,"appmanifest_550.acf");
                Test(!DeskIndex.MatchesManifest(acf),"no Steam manifest");
                string manifest="\"AppState\"\r\n{\r\n\t\"appid\"\t\"550\"\r\n\t\"installdir\"\t\"Left 4 Dead 2\"\r\n}";
                File.WriteAllText(acf,manifest);
                Test(DeskIndex.MatchesManifest(acf),"local Steam app manifest");
                File.WriteAllText(acf,manifest.Replace("550","5500"));
                Test(!DeskIndex.MatchesManifest(acf),"different app rejected");
                File.WriteAllText(acf,manifest.Replace("Left 4 Dead 2","Other"));
                Test(!DeskIndex.MatchesManifest(acf),"different installation rejected");
                foreach(var conflict in new[]{Path.Combine(root,"d3d9.dll"),Path.Combine(b.Bin,"d3d9.dll")})
                {
                    File.WriteAllText(conflict,"other wrapper");
                    ExpectStop(()=>b.Deploy(),"do not stack a second D3D9 provider");
                    Test(!b.Pending && File.ReadAllText(conflict)=="other wrapper" && Hash(b.Engine)==RenderBridge.Stock,
                        "existing graphics provider and engine preserved");
                    File.Delete(conflict);
                }
                File.WriteAllText(b.Executable,"UPDATED BUILD",Encoding.ASCII);
                ExpectStop(()=>b.Deploy(),"unsupported executable");
                Test(!b.Pending && Hash(b.Engine)==RenderBridge.Stock,"unknown game build changed nothing");
                File.WriteAllBytes(b.Executable,GameStack.Fixture());
                Test(RenderBridge.Arguments(false)=="-insecure -windowed -vulkan -novid" &&
                    RenderBridge.Arguments(true).EndsWith(" +sv_lan 1 +wait 9000 +map c1m1_hotel"),"non-secure windowed launch arguments, no arbitrary game commands");
                Test(RenderBridge.Arguments(true,false,true)==RenderBridge.Arguments(true)+" +wait 9000 +quit"&&
                    RenderBridge.Arguments(true,true,true)==RenderBridge.Arguments(true,true)+" +wait 9000 +quit",
                    "only quick test adds a fixed in-game exit to both local paths");
                ExpectStop(()=>RenderBridge.Arguments(false,false,true),"quick test cannot run in the normal menu");
                const string member="dxvk-3.2.1/x64/d3d9.dll";
                var fixture=MockPackage(member,true);var selected=VulkanPackage.TestExtract(fixture);
                CheckMaterials(root,selected);
                CheckCrowd(root,b,selected);
                CheckStack(root,b,selected);
                Test(selected.Length==1024&&selected[0]=='M',"only the named x64 provider is read, no tar paths extracted");
                ExpectStop(()=>VulkanPackage.TestExtract(MockPackage(member,false)),"reject a renamed 32-bit provider");
                ExpectStop(()=>VulkanPackage.TestExtract(MockPackage("../"+member,true)),"ignore archive path traversal");
                string fake=Path.Combine(root,VulkanPackage.Name);
                File.WriteAllBytes(fake,fixture);
                ExpectStop(()=>RenderBridge.RunProbe(root,fake),"untrusted package rejected before starting a probe");
                Test(!b.Pending&&Hash(b.Engine)==RenderBridge.Stock,"rejected Vulkan choice leaves game unmodified");
                Test(!RenderBridge.Arguments(true).Contains("-desk-vulkan")&&
                     RenderBridge.Arguments(true,true)=="-insecure -windowed -vulkan -novid -desk-vulkan +sv_lan 1 +wait 9000 +map c1m1_hotel","only explicit Vulkan selection passes the extra flag");
                b.Deploy(selected);
                Test(Hash(b.VulkanPath)==Hash(selected),"isolated optional provider staging");
                new RenderBridge(root).Restore();
                Test(!b.Pending&&Hash(b.Engine)==RenderBridge.Stock,"five-field provider ticket restored");
                b.Deploy(selected);File.WriteAllText(b.VulkanPath,"modified");
                ExpectStop(()=>b.Restore(),"external Vulkan replacement preserved");
                Test(File.ReadAllText(b.VulkanPath)=="modified"&&Hash(b.Engine)==RenderBridge.Stock,"stock restored ahead of optional component conflict");
                File.Delete(b.VulkanPath);b.Restore();
                b.Deploy();
                Test(b.Pending&&Hash(b.StockPath)==RenderBridge.Stock&&File.ReadAllBytes(b.Engine)[0]=='M',"stage package and keep original");
                ExpectStop(()=>b.Deploy(),"no second deployment");
                var fresh=new RenderBridge(root);fresh.Restore();
                Test(!fresh.Pending && Hash(b.Engine)==RenderBridge.Stock,"another instance restores after interruption");
                b.Restore();Test(!b.Pending&&Hash(b.Engine)==RenderBridge.Stock,"idempotent restore");
                File.WriteAllText(b.Engine,"foreign");
                ExpectStop(()=>b.Deploy(),"existing custom renderer");
                Test(File.ReadAllText(b.Engine)=="foreign"&&!b.Pending,"custom file preserved");
                File.WriteAllBytes(b.Engine,original);
                Directory.CreateDirectory(b.Folder);
                ExpectStop(()=>b.Deploy(),"foreign folder");
                ExpectStop(()=>b.Restore(),"unowned folder never touched");
                Directory.Delete(b.Folder);
                b.Deploy();
                var bridge=File.ReadAllBytes(b.Engine);
                File.WriteAllText(b.Engine,"game updated");
                ExpectStop(()=>b.Restore(),"Steam update during session");
                Test(File.ReadAllText(b.Engine)=="game updated"&&Hash(b.StockPath)==RenderBridge.Stock,"external update and backup both retained");
                File.WriteAllBytes(b.Engine,bridge);
                File.WriteAllText(b.StockPath,"corrupt");
                ExpectStop(()=>b.Restore(),"corrupt backup");
                Test(Hash(b.Engine)==Hash(bridge),"damaged backup was not placed in game");
                File.WriteAllBytes(b.StockPath,original);
                File.Delete(b.Engine);b.Restore();
                Test(Hash(b.Engine)==RenderBridge.Stock&&!b.Pending,"recover missing target");
                b.Deploy();
                var note=Path.Combine(b.Folder,"session.dat");var raw=File.ReadAllBytes(note);
                File.WriteAllText(note,"untrusted");
                ExpectStop(()=>b.Restore(),"reject modified ownership record");
                File.WriteAllBytes(note,raw);
                string other=Path.Combine(b.Folder,"user.txt");File.WriteAllText(other,"user data");
                ExpectStop(()=>b.Restore(),"unexpected files reported");
                Test(Hash(b.Engine)==RenderBridge.Stock && File.ReadAllText(other)=="user data","unknown file preserved after restoring original");
                File.Delete(other);b.Restore();
                Test(!b.Pending,"recover interrupted cleanup");
                b.Deploy();string log=Path.Combine(b.Folder,"host.log");File.WriteAllText(log,"unrelated");
                ExpectStop(()=>b.Restore(),"retain foreign log");
                Test(File.ReadAllText(log)=="unrelated"&&Hash(b.Engine)==RenderBridge.Stock,"foreign log contents unchanged");
                File.Delete(log);b.Restore();
                b.Deploy();File.WriteAllText(b.HostPath,"other host");
                ExpectStop(()=>b.Restore(),"keep external executable");
                Test(Hash(b.Engine)==RenderBridge.Stock && File.ReadAllText(b.HostPath)=="other host","independent restore completes before conflict warning");
                File.Delete(b.HostPath);b.Restore();
                Test(!b.Pending&&File.ReadAllText(neighbor)=="keep","sibling preserved");
                Test(RenderBridge.RunProbe(root).Contains("RGB different=0/76800"),"embedded x86/x64 rendering test");
                Test(!Directory.GetDirectories(Journal.Store(root),"test-*").Any(),"self-test cleaned its private directory");
                var stderr=Console.Error;
                using(var capture=new StringWriter())
                {
                    Console.SetError(capture);
                    try{
                        Test(RenderBridge.Worker(new[]{"desk","--desk-render",root,"unknown"})!=0 && !b.Pending,"unknown launch mode blocked");
                        Test(RenderBridge.ReadWorkerError(new StringReader("startup log"+capture+"\nengine log\nL4D2Desk.Worker/1 %"))=="启动参数不正确。",
                            "guardian diagnostic survives inherited game logs and malformed suffix");
                        Test(RenderBridge.ReadWorkerError(new StringReader("ordinary log\nZGlhZ25vc3RpYw==\nL4D2Desk.Worker/1 /w=="))=="",
                            "ordinary game output and non-UTF8 payloads are ignored");
                    }
                    finally{Console.SetError(stderr);}
                }
                CheckTools(root);
                Console.WriteLine("PASS "+count+" render checks");return 0;
            }
            catch(Exception e){Console.Error.WriteLine(e);return 1;}
        }
    }
}
#endif
