using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    // Separate from successful FPS comparisons. A crash may have no Present, address
    // sample or game-generated dump. Keep missing metrics distinct from a real zero.
    internal sealed class Flight
    {
        internal const int Keep=90;
        internal DateTime Start,End;
        internal int Pid,Backend,Scene,Exit,Pool,Stack,ScriptFailure;
        internal TextureStatus Texture;
        internal bool Finished,Restored,WorkshopGap;
        internal long Peak,Minimum=-1,Host,Errors;
        internal HordePlan Plan;
        internal HordePulse Pulse;
        internal bool Starved;
        // Stored separately so previous releases can still read every v1 flight.
        internal ExitEvidence Evidence;
        internal readonly List<long[]> Rows=new List<long[]>();
        // A second, bounded series survives level changes and the 90-second rolling window.
        // Keep the last real sample of each bucket, merging older buckets in pairs.
        internal const int TrendLimit=180;
        internal int Stride=10;
        internal readonly List<long[]> Trend=new List<long[]>();
        internal static readonly string[] TrendColumns={Ui.T("开始时间"),Ui.T("渲染"),Ui.T("方案"),Ui.T("秒"),Ui.T("游戏已用地址_字节"),Ui.T("最大连续空闲_字节"),Ui.T("渲染进程私有_字节"),Ui.T("当前渲染资源"),Ui.T("累计创建资源")};
        internal IEnumerable<string[]> ExportTrend()
        {
            var prefix=new[]{Start.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture),Api,Mode};
            return Trend.Select(row=>prefix.Concat(row.Select(x=>x<0?"":x.ToString(CultureInfo.InvariantCulture))).ToArray());
        }
        void Track(long[] metrics,RenderSample sample)
        {
            if(!sample.HasAddress&&!sample.Paired)return;
            var objects=sample.Paired&&sample.Frames>0&&sample.Created>0&&sample.Resources<=sample.Created;
            var row=new[]{metrics[0],metrics[1],metrics[2],metrics[3],objects?sample.Resources:-1,objects?sample.Created:-1};
            if(Trend.Count>0&&row[0]/Stride==Trend.Last()[0]/Stride)Trend[Trend.Count-1]=row;
            else if(Trend.Count==0||row[0]>Trend.Last()[0])Trend.Add(row);
            while(Trend.Count>TrendLimit)
            {
                Stride*=2;
                for(int i=Trend.Count-1;i>0;i--)
                    if(Trend[i][0]/Stride==Trend[i-1][0]/Stride)Trend.RemoveAt(i-1);
            }
        }
        internal string Api=>(Backend==0?Ui.T("原版 D3D9"):Backend==2?Ui.T("64 位 Vulkan"):Ui.T("64 位 D3D9"))+
            (Pool==2?Ui.T(" · 骨骼池 4 MiB"):Pool==1?Ui.T(" · 骨骼池待确认"):"")+
            (Stack==2?Ui.T(" · 栈 2 MiB"):Stack==1?Ui.T(" · 栈待确认"):"")+Texture.Label;
        internal string Mode=>Plan!=null?Plan.Label+(Plan.Mode==1?" · "+Plan.Start.Title:""):Scene==3?Ui.T("旅馆快测"):Scene==1?Ui.T("选图启动"):Ui.T("主菜单");
        // Checkpoints have neither flag. A restored session can lack its final
        // telemetry while still having a real game exit code. Keep the v1 layout.
        internal bool StatsIncomplete=>!Finished&&Restored;
        internal string RenderErrorCount=>Ui.T("渲染错误 ")+Errors.ToString("N0",CultureInfo.InvariantCulture)+(Ui.English?"":Ui.T(" 次"));
        internal bool HasExitCode=>Finished||StatsIncomplete;
        internal bool ScriptIncomplete=>ScriptFailure!=0||Plan!=null&&(Pulse==null||Starved||Pulse.State>=5||(Plan.Mode>=2&&Pulse.State!=3)||(Plan.Mode==2&&Pulse.Accepted<Plan.Goal));
        internal bool Incomplete=>StatsIncomplete||Texture.Mode==1||Texture.Errors!=0||WorkshopGap||Pool==1||Stack==1||ScriptIncomplete;
        // Rendering errors are valid telemetry. Keep the actual exit code and
        // final statistics, but do not use this run as a performance baseline.
        internal bool CanCompare=>Evidence==null&&Finished&&Restored&&!Incomplete&&Exit==0&&Errors==0;
        bool CompletedStep=>Plan?.Mode==3&&CanCompare&&Peak>0&&Pulse?.Peak>0;
        internal Flight Counterpart(IEnumerable<Flight> sessions)
        {
            if(!CompletedStep)return null;
            return sessions.Where(x=>x.CompletedStep&&x.Texture.Mode==Texture.Mode&&x.Pool==Pool&&x.Stack==Stack&&x.Plan.Key==Plan.Key&&(x.Backend==0)!=(Backend==0))
                .OrderBy(x=>Math.Abs((x.Start-Start).Ticks)).FirstOrDefault();
        }
        internal string ScriptProblem=>ScriptFailure==1?Ui.T("脚本安装失败"):ScriptFailure==2?Ui.T("脚本锁定失败"):"";
        string ExitStatus=>Evidence!=null&&Restored?(Evidence.Dump!=null?(Exit==0?Ui.T("检测到游戏转储"):Ui.T("游戏崩溃")):Ui.T("渲染异常")):StatsIncomplete?Ui.T("统计未完整"):!Finished?Ui.T("记录中断"):!Restored?Ui.T("待还原"):Exit!=0?Ui.T("异常退出"):WorkshopGap?Ui.T("工坊待核对"):Pulse?.State==10?Ui.T("手动停止"):Incomplete?Ui.T("未完成"):Ui.T("正常退出");
        internal string Status
        {
            get
            {
                string state=ExitStatus;
                if(ScriptFailure!=0)
                    state=(StatsIncomplete||Finished&&(!Restored||Exit!=0||WorkshopGap)?state+" · ":"")+ScriptProblem;
                return Errors==0?state:state+Ui.T(" · 渲染错误 ")+Errors.ToString(CultureInfo.InvariantCulture);
            }
        }
        internal string Label=>Start.ToLocalTime().ToString("MM/dd HH:mm:ss",CultureInfo.InvariantCulture)+"  ·  "+Mode+"  ·  "+Api+"  ·  "+Status;
        internal static readonly string[] Columns={Ui.T("秒"),Ui.T("游戏已用地址_字节"),Ui.T("最大连续空闲_字节"),Ui.T("渲染进程私有_字节"),"FPS_x10",Ui.T("低1%_x10"),Ui.T("P99_微秒"),Ui.T("渲染错误"),Ui.T("累计帧数"),
            Ui.T("脚本步"),Ui.T("阶段"),Ui.T("存活"),Ui.T("峰值"),Ui.T("前方"),Ui.T("预留"),Ui.T("已生成"),Ui.T("尝试"),Ui.T("等待次数"),Ui.T("目标")};
        internal static readonly string[] ExportColumns=new[]{Ui.T("开始时间"),Ui.T("渲染"),Ui.T("方案"),Ui.T("状态"),Ui.T("游戏退出码"),Ui.T("本轮上限"),Ui.T("计划总数")}.Concat(Columns).ToArray();
        internal IEnumerable<string[]> ExportRows(bool live=false)
        {
            var prefix=new[]{Start.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture),
                Api,Mode,live&&!HasExitCode?Ui.T("采集中"):Status,HasExitCode?Exit.ToString(CultureInfo.InvariantCulture):"",Plan?.Cap.ToString(CultureInfo.InvariantCulture)??"",
                Plan?.Goal.ToString(CultureInfo.InvariantCulture)??""};
            return Rows.Select(row=>prefix.Concat(row.Select(x=>x<0?"":x.ToString(CultureInfo.InvariantCulture))).ToArray());
        }
        internal void Observe(RenderSample sample,DateTime utc,HordePulse final=null)
        {
            if(sample!=null&&sample.Game!=Pid)return;
            if(utc<Start)utc=Start;
            End=utc;
            if(sample!=null)
            {
                if(sample.Paired)Texture.Merge(sample.Texture);
                Pool=Math.Max(Pool,sample.Pool);Stack=Math.Max(Stack,sample.Stack);
                if(sample.HasAddress){Peak=Math.Max(Peak,sample.Used);Minimum=Minimum<0?sample.MaxFree:Math.Min(Minimum,sample.MaxFree);}
                Host=Math.Max(Host,sample.HostPrivate);Errors=Math.Max(Errors,sample.Errors);
            }
            var pulse=final??sample?.Horde;
            // A completed script stops writing. Never extend its last count as a new
            // measurement across the menu or a pause. Keep the summary separately.
            if(pulse!=null&&Pulse!=null&&(pulse.Tick<Pulse.Tick||pulse.Tick==Pulse.Tick&&Pulse.Terminal))pulse=null;
            if(pulse!=null)
            {
                if(Pulse==null||pulse.Tick!=Pulse.Tick)lastPulse=utc;
                Pulse=HordePulse.Decode(pulse.Values);
            }
            Starved=Pulse!=null&&!Pulse.Terminal&&utc-lastPulse>TimeSpan.FromSeconds(10);
            if(sample==null&&pulse==null)return;
            var perf=sample?.Performance;
            bool paired=sample!=null&&sample.Paired,addr=sample!=null&&sample.HasAddress;
            long seconds=(long)(utc-Start).TotalSeconds;
            long[] metrics={seconds,addr?sample.Used:-1,addr?sample.MaxFree:-1,paired?sample.HostPrivate:-1,perf?.Fps10??-1,
                perf!=null&&perf.Low10>0?perf.Low10:-1,perf?.P99Us??-1,paired&&sample.Frames>0?sample.Errors:-1,
                sample?.Total?.Frames??(paired&&sample.Frames>0?sample.Frames:-1)};
            if(sample!=null)Track(metrics,sample);
            if(sample==null&&Rows.Count!=0&&Rows.Last()[0]==seconds)Array.Copy(Rows.Last(),1,metrics,1,8);
            var row=metrics.Concat(pulse!=null&&!Starved?pulse.Values.Select(v=>(long)v):Enumerable.Repeat(-1L,10)).ToArray();
            if(Rows.Count>0&&seconds<=Rows.Last()[0])Rows[Rows.Count-1]=row;
            else Rows.Add(row);
            while(Rows.Count>Keep||Rows[0][0]+Keep<=seconds)Rows.RemoveAt(0);
        }
        DateTime lastPulse;
        internal void Seal(int code,DateTime utc,bool restored,bool statsComplete=true)
        {
            // A Workshop warning requires Finished in the existing history format.
            Finished=statsComplete||Backend==0||code!=0||!restored||WorkshopGap;
            Exit=code;Restored=restored;End=utc<Start?Start:utc;
        }
        static string Numbers(IEnumerable<long> a)=>string.Join(",",a.Select(x=>x.ToString(CultureInfo.InvariantCulture)));
        internal string Encode()
        {
            var meta=Numbers(new long[]{Start.Ticks,End.Ticks,Pid,Backend,Scene,Exit,Finished?1:0,Restored?1:0,Peak,Minimum,Host,Errors,Starved?1:0});
            // Keep the original byte representation for older records and standard runs.
            if(Pool!=0||WorkshopGap)meta+=","+Pool.ToString(CultureInfo.InvariantCulture);
            if(ScriptFailure!=0)
            {
                Assert(Plan?.Dense==true&&Pool!=0&&(ScriptFailure==1||ScriptFailure==2),Ui.T("脚本状态无效。"));
                meta+=","+Numbers(new long[]{WorkshopGap?1:0,Stack,ScriptFailure});
            }
            else if(Stack!=0)
            {
                Assert(Pool!=0&&(Stack==1||Stack==2),Ui.T("线程栈状态无效。"));
                meta+=","+Numbers(new long[]{WorkshopGap?1:0,Stack});
            }
            else if(WorkshopGap)meta+=",1";
            var tail=Trend.Count==0?"":"~"+Stride.ToString(CultureInfo.InvariantCulture)+"|"+string.Join("|",Trend.Select(Numbers));
            Assert(Backend!=0||Texture.Mode==0,Ui.T("原版不记录按需纹理。"));
            return Texture.Prefix()+meta+";"+(Plan?.Key??"-")+";"+(Pulse==null?"-":Numbers(Pulse.Values.Select(i=>(long)i)))+";"+string.Join(";",Rows.Select(Numbers))+tail;
        }
        static long[] Values(string part,int size)
        {
            var fields=part.Split(',');
            var v=new long[size];
            Assert(fields.Length==size,Ui.T("读数列数不符。"));
            for(int j=0;j<v.Length;j++)
                Assert(long.TryParse(fields[j],NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out v[j]),Ui.T("读数无效。"));
            return v;
        }
        internal static Flight Decode(string line)
        {
            TextureStatus texture;
            Assert(TextureStatus.ReadPrefix(ref line,out texture),Ui.T("无效的纹理记录。"));
            int index=line.IndexOf('~');
            var parts=(index<0?line:line.Substring(0,index)).Split(';');
            Assert(parts.Length>=4&&parts.Length<=Keep+3,Ui.T("记录长度错误。"));
            int width=parts[0].Count(c=>c==',')+1;
            Assert(width>=13&&width<=17,Ui.T("记录列数错误。"));
            var v=Values(parts[0],width);
            Assert(width==13||v[13]==1||v[13]==2||(width==15&&v[13]==0),Ui.T("骨骼池状态无效。"));
            Assert(width<16||(width==17&&v[15]==0)||v[15]==1||v[15]==2,Ui.T("线程栈状态无效。"));
            Assert(width<15||(width>=16&&v[14]==0)||(v[14]==1&&v[6]==1&&(v[4]!=0||parts[1]!="-")),Ui.T("工坊状态无效。"));
            Assert(v[0]>0&&v[0]<=v[1]&&v[1]<=DateTime.MaxValue.Ticks&&v[2]>0&&v[2]<=int.MaxValue&&v[3]>=0&&v[3]<=2&&
                   (v[4]==0||v[4]==1||v[4]==3)&&v[5]>=int.MinValue&&v[5]<=int.MaxValue&&v[6]>=0&&v[6]<=1&&v[7]>=0&&v[7]<=1&&
                   v[8]>=0&&v[8]<=RenderSample.Limit&&v[9]>=-1&&v[9]<=RenderSample.Limit&&v[10]>=0&&v[10]<=1L<<48&&v[11]>=0&&
                   v[12]>=0&&v[12]<=1,Ui.T("记录超出范围。"));
            Assert(v[3]!=0||texture.Mode==0,Ui.T("原版不记录按需纹理。"));
            var result=new Flight {Texture=texture,Start=new DateTime(v[0],DateTimeKind.Utc),End=new DateTime(v[1],DateTimeKind.Utc),Pid=(int)v[2],
                Backend=(int)v[3],Scene=(int)v[4],Exit=(int)v[5],Finished=v[6]==1,Restored=v[7]==1,Peak=v[8],Minimum=v[9],
                Host=v[10],Errors=v[11],Starved=v[12]==1,Pool=width>=14?(int)v[13]:0,WorkshopGap=width>=15&&v[14]==1,
                Stack=width>=16?(int)v[15]:0,Plan=parts[1]=="-"?null:HordePlan.Decode(parts[1])};
            if(width==17)
            {
                Assert(result.Plan?.Dense==true&&(v[16]==1||v[16]==2),Ui.T("脚本状态无效。"));
                result.ScriptFailure=(int)v[16];
            }
            if(parts[2]!="-")
            {
                result.Pulse=HordePulse.Decode(Values(parts[2],10).Select(n=>checked((int)n)).ToArray());
                Assert(result.Pulse!=null&&result.Plan!=null,Ui.T("尸潮记录无效。"));
            }
            if(parts.Length>4||parts[3].Length!=0)
                foreach(string row in parts.Skip(3))
                {
                    var fields=Values(row,Columns.Length);
                    Assert(fields.All(n=>n>=-1&&n<=1L<<50)&&fields[0]>=0&&fields[0]<315360000 &&
                        (result.Rows.Count==0||result.Rows.Last()[0]<fields[0])&&fields[1]<=RenderSample.Limit&&fields[2]<=RenderSample.Limit,
                        Ui.T("时间线无效。"));
                    if(fields.Skip(9).Any(n=>n>=0))Assert(result.Plan!=null&&HordePulse.Decode(fields.Skip(9).Select(n=>checked((int)n)).ToArray())!=null,Ui.T("采样阶段无效。"));
                    result.Rows.Add(fields);
                }
            if(index>=0)
            {
                var cells=line.Substring(index+1).Split('|');
                Assert(cells.Length>=2&&cells.Length<=TrendLimit+1,Ui.T("整局曲线长度错误。"));
                int stride;
                Assert(int.TryParse(cells[0],NumberStyles.None,CultureInfo.InvariantCulture,out stride)&&stride>=10&&stride<=167772160&&
                    stride%10==0&&((stride/10)&(stride/10-1))==0,Ui.T("整局采样间隔无效。"));
                result.Stride=stride;
                foreach(var part in cells.Skip(1))
                {
                    var a=Values(part,6);
                    Assert(a.All(n=>n>=-1&&n<=1L<<50)&&a[0]>=0&&a[0]<315360000&&
                        (result.Trend.Count==0||result.Trend.Last()[0]/stride<a[0]/stride)&&a[1]<=RenderSample.Limit&&
                        a[2]<=RenderSample.Limit&&a[3]<=1L<<48&&((a[4]==-1&&a[5]==-1)||(a[4]>=0&&a[5]>=a[4])),
                        Ui.T("整局曲线数据无效。"));
                    result.Trend.Add(a);
                }
            }
            return result;
        }
    }

    // Only the single session guardian writes under the game's existing exclusive lock.
    // A damaged or foreign history stays intact. A separate checkpoint still covers
    // an abnormal client exit or an interrupted restore.
    internal sealed class FlightBook
    {
        const string Header="L4D2Desk-Flight/1\n";
        internal const int Limit=18;
        const string ExitHeader="L4D2Desk-Exit/1\n";
        readonly string dir,log,pending,incidents;
        string owned;
        internal FlightBook(string root)
        {
            dir=Journal.Store(root);
            log=Path.Combine(dir,"stability.log");
            pending=Path.Combine(dir,"stability.latest");
            incidents=Path.Combine(dir,"stability.exits");
        }
        static byte[] Pack(IEnumerable<Flight> rows)=>Encoding.ASCII.GetBytes(Header+string.Join("\n",rows.Select(x=>x.Encode())));
        byte[] ReadData(string file,int limit,out string hash)
        {
            hash="-";
            if(!Exists(file))return null;
            Dir(dir);
            // The guardian atomically replaces its checkpoint. Observing a live
            // session must not make the next replacement fail with a sharing error.
            Regular(file);
            byte[] data;
            using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete))
            using(var reader=new BinaryReader(stream))
            {
                Assert(stream.Length<=limit,Ui.T("记录超出限制。"));
                data=reader.ReadBytes((int)stream.Length);
            }
            hash=Hash(data);
            return data;
        }
        Flight[] ReadFile(string file,out string hash)
        {
            var data=ReadData(file,1024*1024,out hash);
            if(data==null)return new Flight[0];
            string value=Encoding.ASCII.GetString(data);
            Assert(value.StartsWith(Header,StringComparison.Ordinal),Ui.T("记录格式未知，原文件已保留。"));
            var lines=value.Substring(Header.Length).Split('\n');
            Assert(lines.Length>=1&&lines.Length<=(file==pending?1:Limit),Ui.T("记录数量不符。"));
            var rows=lines.Select(Flight.Decode).ToArray();
            Assert(Hash(Pack(rows))==hash,Ui.T("记录发生变化，已保留。"));
            return rows;
        }
        internal static string LiveScriptProblem(string root,RenderSample sample)
        {
            if(!sample.Running||sample.Plan?.Dense!=true)return "";
            try
            {
                var book=new FlightBook(root);
                string hash;
                var live=book.ReadFile(book.pending,out hash).SingleOrDefault();
                if(live==null||live.ScriptFailure==0||live.Finished||live.Restored||live.Pid!=sample.Game||
                    live.Plan?.Key!=sample.Plan.Key||live.Start>DateTime.UtcNow)return "";
                // A checkpoint from a crashed session may have a recycled PID.
                using(var game=System.Diagnostics.Process.GetProcessById(sample.Game))
                    return game.StartTime.ToUniversalTime()<=live.Start&&!game.HasExited?live.ScriptProblem:"";
            }
            catch(Exception){return "";} // Optional history must never interrupt live telemetry.
        }
        internal Flight[] List(out string issue)
        {
            var rows=new List<Flight>();issue="";
            foreach(var source in new[]{pending,log})
            {
                try{string h;rows.AddRange(ReadFile(source,out h));}
                catch(Exception){issue=Ui.T("有一份记录不可读，已保留原文件。");}
            }
            var list=rows.OrderByDescending(x=>x.Start).ThenByDescending(x=>x.Finished)
                .GroupBy(x=>x.Start).Select(x=>x.First()).Take(Limit).ToArray();
            try
            {
                var details=ReadEvidence(out _);
                foreach(var f in list)
                    if(f.HasExitCode&&details.TryGetValue(ExitEvidence.Key(f),out var evidence))f.Evidence=evidence;
            }
            catch(Exception){issue=Ui.T("部分诊断无法读取，原文件已保留。");}
            return list;
        }
        Dictionary<string,ExitEvidence> ReadEvidence(out string hash)
        {
            var result=new Dictionary<string,ExitEvidence>(StringComparer.Ordinal);
            var raw=ReadData(incidents,16384,out hash);
            if(raw==null)return result;
            string text=Encoding.ASCII.GetString(raw);
            if(!text.StartsWith(ExitHeader,StringComparison.Ordinal))throw new InvalidDataException();
            string body=text.Substring(ExitHeader.Length);
            if(body=="")return result;
            foreach(string line in body.Split('\n'))
            {
                var halves=line.Split(';');
                if(halves.Length!=2||result.Count>=Limit)throw new InvalidDataException();
                var v=halves[0].Split(',');
                if(v.Length!=5)throw new InvalidDataException();
                var inv=CultureInfo.InvariantCulture;
                var f=new Flight{Start=new DateTime(long.Parse(v[0],inv),DateTimeKind.Utc),
                    End=new DateTime(long.Parse(v[1],inv),DateTimeKind.Utc),Pid=int.Parse(v[2],inv),
                    Backend=int.Parse(v[3],inv),Exit=int.Parse(v[4],inv),Finished=true};
                if(f.Start.Ticks==0||f.End<f.Start||f.Pid<=0||f.Backend<0||f.Backend>2||
                   ExitEvidence.Key(f)!=halves[0])throw new InvalidDataException();
                result.Add(halves[0],ExitEvidence.Unpack(halves[1],f));
            }
            return result;
        }
        void Remember(Flight current,Flight[] history)
        {
            // Publish the optional summary only after the primary flight is safe.
            // Prune in step with the last 18 flights. Don't touch a damaged file.
            if(current.Evidence==null&&!Exists(incidents))return;
            var details=ReadEvidence(out var before);
            if(current.Evidence!=null)
            {
                var encoded=current.Evidence.Pack();
                details[ExitEvidence.Key(current)]=ExitEvidence.Unpack(encoded,current);
            }
            var keys=history.Where(f=>f.HasExitCode).Select(ExitEvidence.Key).Where(details.ContainsKey);
            var data=Encoding.ASCII.GetBytes(ExitHeader+string.Join("\n",keys.Select(k=>k+";"+details[k].Pack())));
            if(Hash(data)!=before)Put(incidents,before,data);
        }
        void Put(string file,string before,byte[] raw)
        {
            Assert(raw.Length<=1024*1024,Ui.T("记录超出限制。"));
            Directory.CreateDirectory(dir);Dir(dir);
            string tmp=Path.Combine(dir,Guid.NewGuid().ToString("N")+".flight");
            try
            {
                using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {f.Write(raw,0,raw.Length);f.Flush(true);}
                Expect(tmp,Hash(raw));Expect(file,before);
                if(before=="-")File.Move(tmp,file);else File.Replace(tmp,file,null);
            }
            finally{if(Exists(tmp)&&Optional(tmp)==Hash(raw))File.Delete(tmp);}
        }
        Flight[] Append(Flight one)
        {
            string previous;
            var rows=ReadFile(log,out previous);
            var next=new[]{one}.Concat(rows.Where(x=>x.Start!=one.Start)).OrderByDescending(x=>x.Start).Take(Limit).ToArray();
            Put(log,previous,Pack(next));
            return next;
        }
        internal void Checkpoint(Flight current)
        {
            if(owned==null)
            {
                string first;var last=ReadFile(pending,out first);
                if(last.Length!=0 && last[0].Start!=current.Start)Append(last[0]);
                owned=first;
            }
            var rows=new[]{current};
            var bytes=Pack(rows);Put(pending,owned,bytes);owned=Hash(bytes);
        }
        internal bool Finish(Flight current)
        {
            try{Checkpoint(current);}catch(Exception){ /* still try the primary log */ }
            try
            {
                var history=Append(current);
                if(owned!=null&&owned!="-"&&Exists(pending)&&Optional(pending)==owned)File.Delete(pending);
                try{Remember(current,history);}catch(Exception){return current.Evidence==null;}
                return true;
            }
            catch(Exception){return false;}
        }
    }
}
