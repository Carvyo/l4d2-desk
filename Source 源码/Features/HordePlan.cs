using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    // Only named base-game starts can reach the command line or the local script.
    // Reading a VPK title or a user's file name must never create a launch option.
    internal sealed class CampaignStart
    {
        internal const int Highway=2;
        internal readonly int Id;
        internal readonly string Map,Title,Folder;
        CampaignStart(int id,string map,string title,string folder="left4dead2")
        {Id=id;Map=map;Title=title;Folder=folder;}
        public override string ToString()=>Title;
        internal static readonly CampaignStart[] All={
            new CampaignStart(1,"c1m1_hotel",Ui.T("死亡中心 · 旅馆")),
            new CampaignStart(2,"c2m1_highway",Ui.T("黑色狂欢节 · 高速公路")),
            new CampaignStart(3,"c3m1_plankcountry",Ui.T("沼泽激战 · 乡村")),
            new CampaignStart(4,"c4m1_milltown_a",Ui.T("暴风骤雨 · 密尔城")),
            new CampaignStart(5,"c5m1_waterfront",Ui.T("教区 · 码头")),
            new CampaignStart(6,"c6m1_riverbank",Ui.T("短暂时刻 · 河畔"),"left4dead2_dlc1"),
            new CampaignStart(7,"c7m1_docks",Ui.T("牺牲 · 码头"),"left4dead2_dlc2"),
            new CampaignStart(8,"c8m1_apartment",Ui.T("毫不留情 · 公寓"),"left4dead2_dlc2"),
            new CampaignStart(9,"c9m1_alleys",Ui.T("坠机险途 · 小巷"),"left4dead2_dlc3"),
            new CampaignStart(10,"c10m1_caves",Ui.T("死亡丧钟 · 收费公路"),"left4dead2_dlc3"),
            new CampaignStart(11,"c11m1_greenhouse",Ui.T("静寂时分 · 花房"),"left4dead2_dlc3"),
            new CampaignStart(12,"c12m1_hilltop",Ui.T("血腥收获 · 森林"),"left4dead2_dlc3"),
            new CampaignStart(13,"c13m1_alpinecreek",Ui.T("刺骨寒溪 · 高山小溪"),"left4dead2_dlc3"),
            new CampaignStart(14,"c14m1_junkyard",Ui.T("临死一搏 · 废物场"),"update")
        };
        internal static CampaignStart Find(int id)
        {
            Assert(id>=1&&id<=All.Length&&All[id-1].Id==id,Ui.T("不支持这个战役起点。"));
            return All[id-1];
        }
        internal bool Available(string root)
        {
            if(string.IsNullOrEmpty(root))return false;
            try
            {
                var dir=Path.Combine(root,Folder,"maps");
                var file=Path.Combine(dir,Map+".bsp");
                if(!File.Exists(file))return false;
                Dir(Path.Combine(root,Folder));Dir(dir);Regular(file);
                using(var reader=new BinaryReader(new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read)))
                    return reader.BaseStream.Length>=1036&&reader.ReadUInt32()==0x50534256; // VBSP
            }
            catch(Exception e) when(e is IOException||e is UnauthorizedAccessException||e is InvalidDataException||e is ArgumentException||
                e is InvalidOperationException||e is System.Security.SecurityException){return false;}
        }
    }

    // All CLI variants, filenames and console commands are assembled from closed choices.
    internal sealed class HordePlan
    {
        internal readonly int Mode,Cap,Goal;
        internal static readonly int[] Caps={180,300,420,720,780};
        internal bool Dense=>Cap>420;
        internal static readonly int[] Goals={500,1000,1500,2000};
        internal readonly CampaignStart Start;
        internal string Map=>Start.Map;
        internal static readonly string[] Titles={Ui.T("常规"),Ui.T("本地守护"),Ui.T("分批尸潮"),Ui.T("阶梯压测")};
        internal string Label=>Titles[Mode];
        internal string Key=>string.Format(CultureInfo.InvariantCulture,"horde-{0}-{1}-{2}",Mode,Cap,Goal)+
            (Start.Id==CampaignStart.Highway?"":"-c"+Start.Id.ToString(CultureInfo.InvariantCulture));
        internal HordePlan(int mode,int cap,int goal,int campaign=CampaignStart.Highway)
        {
            Assert(mode>=1 && mode<=3 && Caps.Contains(cap) && (mode==2?Goals.Contains(goal):goal==0),Ui.T("尸潮模式或数量不受支持。"));
            Assert(mode==1||campaign==CampaignStart.Highway,Ui.T("分批和阶梯测试使用固定起点。"));
            Start=CampaignStart.Find(campaign);
            Mode=mode;Cap=cap;Goal=goal;
        }
        internal static HordePlan Decode(string key)
        {
            var m=Regex.Match(key??"",@"\Ahorde-([123])-([0-9]{3})-([0-9]{1,4})(?:-c([1-9]|1[0-4]))?\z");
            Assert(m.Success,Ui.T("无法识别尸潮方案。"));
            var p=new HordePlan(int.Parse(m.Groups[1].Value,CultureInfo.InvariantCulture),int.Parse(m.Groups[2].Value,CultureInfo.InvariantCulture),
                int.Parse(m.Groups[3].Value,CultureInfo.InvariantCulture),m.Groups[4].Success?int.Parse(m.Groups[4].Value,CultureInfo.InvariantCulture):CampaignStart.Highway);
            Assert(key==p.Key,Ui.T("尸潮参数格式无效。"));return p;
        }
        internal string Detail=>Mode==1?Ui.T("限制过高的导演上限，不主动刷怪"):Mode==2?Ui.T("分批生成 ")+Goal.ToString("N0")+Ui.T(" 只，保留队友火力"):Ui.T("分三档增加负载，控制队友开火，结束后自动退出");
        internal string Commands(string id)
        {
            Assert(HordeFiles.ValidId(id),Ui.T("本次标识无效。"));
            // A direct +map at process start can bypass Steam Workshop mounting. Wait in
            // the menu before entering the local map. The script also verifies the host.
            // On the tested client, a single 9000/14400 wait both quit near the
            // 32 s mark. Keep the in-game exit on two independently bounded waits.
            return " +sv_lan 1 +wait 3600 +map "+Map+" +wait 900 +sv_cheats 1"+
                (Mode>=2?" +god 1 +sv_infinite_ammo 1 +director_stop":"")+
                (Mode==3?" +sb_stop 1 +sb_dont_shoot 1":"")+
                " +script_execute desk10_"+id+(Mode==3?" +wait 2700 +wait 2700 +quit":"");
        }
        internal byte[] Script(string id)
        {
            Assert(HordeFiles.ValidId(id),Ui.T("本次标识无效。"));
            using(var input=Assembly.GetExecutingAssembly().GetManifestResourceStream("Horde.nut"))
            {
                Assert(input!=null && input.Length>512 && input.Length<=24576,Ui.T("缺少或无法读取内置尸潮脚本。"));
                using(var reader=new StreamReader(input,Encoding.ASCII))
                    return Encoding.ASCII.GetBytes(reader.ReadToEnd().Replace("@ID@",id).Replace("@MAP@",Map)
                        .Replace("@MODE@",Mode.ToString(CultureInfo.InvariantCulture)).Replace("@CAP@",Cap.ToString(CultureInfo.InvariantCulture))
                        .Replace("@GOAL@",Goal.ToString(CultureInfo.InvariantCulture)));
            }
        }
    }

    internal sealed class HordePulse
    {
        internal int Tick,State,Live,Peak,Front,Recent,Accepted,Tries,Held,Target;
        internal bool Terminal=>State==3||State>=5&&State!=6;
        internal bool Warning=>State>=5&&State<=9||Live>=500&&Target<=420;
        internal static readonly string[] Labels={Ui.T("等待读数"),Ui.T("正在补充"),Ui.T("等待空位"),Ui.T("已完成"),Ui.T("守护中"),Ui.T("已停止 · 场景不符"),Ui.T("等待可用出生点"),Ui.T("已停止 · 达到限制"),Ui.T("已停止 · 上限不可用"),Ui.T("已停止 · 找不到出生点"),Ui.T("已手动结束")};
        internal string Text=>Labels[State];
        internal int[] Values=>new[]{Tick,State,Live,Peak,Front,Recent,Accepted,Tries,Held,Target};
        internal static HordePulse Parse(string input,string id)
        {
            if(!HordeFiles.ValidId(id)||string.IsNullOrEmpty(input)||input.Length>192)return null;
            string line=input.TrimEnd('\0','\r','\n');
            var fields=line.Split(' ');
            if(fields.Length!=13||fields[0]!="DESK10"||fields[1]!=id||fields[12]!="END")return null;
            int[] v=new int[10];
            for(int i=0;i<v.Length;i++)
                if(!int.TryParse(fields[i+2],NumberStyles.None,CultureInfo.InvariantCulture,out v[i])||v[i]>10000000)return null;
            return Decode(v);
        }
        internal static HordePulse Decode(int[] x)
        {
            if(x.Length!=10||x.Any(v=>v<0||v>10000000)||x[1]<1||x[1]>=Labels.Length||x[2]>x[3]||x[3]>4096||
                x[4]>x[2]||x[5]>32768||x[6]>x[7]||x[8]>x[0]||x[9]>4096)return null;
            return new HordePulse{Tick=x[0],State=x[1],Live=x[2],Peak=x[3],Front=x[4],Recent=x[5],Accepted=x[6],Tries=x[7],Held=x[8],Target=x[9]};
        }
    }

    // A delayed script must only be published once the optional components are
    // confirmed. A temporary sharing lock during pinning must not reinstall it.
    internal sealed class DeferredHorde : IDisposable
    {
        internal enum Step { Waiting, Publishing, Pinning, Active, Failed }
        internal Step State {get;private set;}
        internal int Failure {get;private set;}
        internal string Diagnostic {get;private set;}="";
        readonly Action publish;
        readonly Func<IDisposable> pin;
        IDisposable lease;
        int attempts;
        internal DeferredHorde(Action publish,Func<IDisposable> pin){this.publish=publish;this.pin=pin;}
        internal void Advance(bool ready)
        {
            if(!ready||State==Step.Active||State==Step.Failed)return;
            try
            {
                if(State==Step.Waiting)State=Step.Publishing;
                if(State==Step.Publishing)
                {
                    publish();
                    State=Step.Pinning;
                    attempts=0;
                }
                lease=pin();
                Assert(lease!=null,Ui.T("无法锁定尸潮脚本。"));
                State=Step.Active;
                Diagnostic="";
            }
            catch(Exception ex)
            {
                var e=ex.GetBaseException();
                int code=e.HResult&0xffff;
                Diagnostic=(State==Step.Pinning?Ui.T("无法锁定尸潮脚本。"):Ui.T("无法安装尸潮脚本。"))+" "+e.Message;
                // Retry sharing/lock violations only. A different file, bad hash,
                // denied access or an unknown failure must never be overwritten.
                if(e is IOException&&(code==32||code==33)&&++attempts<3)return;
                Fail();
            }
        }
        void Fail(){Failure=State==Step.Pinning?2:1;State=Step.Failed;}
        internal void Finish()
        {
            if(State==Step.Pinning||State==Step.Publishing)Fail();
        }
        public void Dispose(){lease?.Dispose();lease=null;}
    }
    // The per-user recovery ticket also covers the temporary script and signal.
    internal sealed class HordeFiles
    {
        internal readonly HordePlan Plan;
        internal readonly string Id,Folder,Script,Signal,HashValue;
        readonly int folders;
        internal bool MadeFolder=>(folders&1)!=0;
        bool MadeScripts=>(folders&2)!=0;
        bool MadeEms=>(folders&4)!=0;
        readonly string ems;
        internal static bool ValidId(string id)=>id!=null&&Regex.IsMatch(id,@"\A[a-f0-9]{16}\z");
        internal string Ticket=>string.Join("|","LAB1",Plan.Key,Id,HashValue,folders.ToString(CultureInfo.InvariantCulture));
        HordeFiles(string root,HordePlan plan,string id,string hash,int made)
        {
            Plan=plan;Id=id;HashValue=hash;folders=made;
            Assert(ValidId(id)&&Regex.IsMatch(hash,@"\A[A-F0-9]{64}\z"),Ui.T("无法核对本地脚本指纹。"));
            Folder=Path.Combine(root,@"left4dead2\scripts\vscripts");
            Script=Path.Combine(Folder,"desk10_"+id+".nut");
            ems=Path.Combine(root,@"left4dead2\ems");
            Signal=Path.Combine(ems,"desk10_"+id+".txt");
        }
        internal static HordeFiles Prepare(string root,HordePlan plan)
        {
            var id=Guid.NewGuid().ToString("N").Substring(0,16);
            string game=Path.Combine(root,"left4dead2");Dir(game);
            string parent=Path.Combine(game,"scripts");
            bool hasParent=Exists(parent);
            if(hasParent)Dir(parent);
            int made=!hasParent?3:!Exists(Path.Combine(parent,"vscripts"))?1:0;
            if(!Exists(Path.Combine(game,"ems")))made|=4;
            var lab=new HordeFiles(root,plan,id,Hash(plan.Script(id)),made);
            if(!lab.MadeFolder)Dir(lab.Folder);
            if(!lab.MadeEms)Dir(lab.ems);
            Expect(lab.Script,"-");Expect(lab.Part,"-");Expect(lab.Signal,"-");
            return lab;
        }
        internal static HordeFiles Decode(string root,string ticket)
        {
            string[] a=ticket.Split('|');
            Assert(a.Length==5&&a[0]=="LAB1"&&Regex.IsMatch(a[4],@"\A[013457]\z"),Ui.T("无法核对本地脚本记录。"));
            return new HordeFiles(root,HordePlan.Decode(a[1]),a[2],a[3],a[4][0]-'0');
        }
        int created;
        bool staged;
        string Part=>Script+".part";
        void EnsureDirectory(string path,int flag)
        {
            if((folders&flag)!=0&&(created&flag)==0)
            {
                RenderBridge.Make(path);
                created|=flag;
            }
            Dir(path);
        }
        internal void PrepareFolders()
        {
            EnsureDirectory(Path.GetDirectoryName(Folder),2);
            EnsureDirectory(Folder,1);
            EnsureDirectory(ems,4);
        }
        internal void Install()
        {
            PrepareFolders();
            Expect(Signal,"-");Expect(Script,"-");
            var bytes=Plan.Script(Id);
            Assert(Hash(bytes)==HashValue,Ui.T("脚本版本发生变化。"));
            if(!staged)
            {
                using(var fs=new FileStream(Part,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {fs.Write(bytes,0,bytes.Length);fs.Flush(true);}
                staged=true;
            }
            Expect(Part,HashValue);
            File.Move(Part,Script);
        }
        internal HordePulse Pulse()
        {
            if(!Exists(ems))return null;
            Dir(ems);
            if(!Exists(Signal))return null;
            Regular(Signal);
            using(var f=new FileStream(Signal,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            using(var r=new BinaryReader(f))
            {
                if(f.Length>192)return null;
                return HordePulse.Parse(Encoding.ASCII.GetString(r.ReadBytes(193)),Id);
            }
        }
        internal void Clean()
        {
            var parent=Path.GetDirectoryName(Folder);
            Dir(Path.GetDirectoryName(parent));
            if(Exists(parent))Dir(parent);
            if(Exists(Folder))
            {
                Dir(Folder);
                if(Exists(Script)){Regular(Script);Expect(Script,HashValue);File.Delete(Script);}
                if(Exists(Part))
                {
                    PluginRules.Single(Part);
                    string actual=Hash(Part);
                    if(actual!=HashValue)
                    {
                        byte[] original=Plan.Script(Id),fragment=Read(Part,original.Length);
                        Assert(Hash(original)==HashValue&&fragment.Length<original.Length&&
                            fragment.SequenceEqual(original.Take(fragment.Length)),Ui.T("临时脚本与本局不符，已保留。")+Part);
                        actual=Hash(fragment);
                    }
                    Expect(Part,actual);File.Delete(Part);
                }
                if(MadeFolder&&!Directory.EnumerateFileSystemEntries(Folder).Any()){Dir(Folder);Directory.Delete(Folder);}
            }
            if(MadeScripts&&Exists(parent)&&!Directory.EnumerateFileSystemEntries(parent).Any()){Dir(parent);Directory.Delete(parent);}
            if(!Exists(ems))return;
            Dir(ems);
            if(Exists(Signal))
            {
                var bytes=Read(Signal,192);
                Assert(HordePulse.Parse(Encoding.ASCII.GetString(bytes),Id)!=null,
                    Ui.T("已还原渲染组件。临时读数不完整，已保留，请检查 ")+Signal);
                Expect(Signal,Hash(bytes));File.Delete(Signal);
            }
            if(MadeEms&&!Directory.EnumerateFileSystemEntries(ems).Any()){Dir(ems);Directory.Delete(ems);}
        }
    }
}
