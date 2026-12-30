using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace L4D2Desk
{
    // Bytes are logical VTF member sizes, including the directory preload once.
    // They must never be presented as the game's resident memory or as VRAM.
    internal sealed class TextureItem
    {
        internal string Member;
        internal long Bytes;
        internal int Width, Height, Frames;
        internal string Detail => Width==0?Ui.T("尺寸未知"):Width+" × "+Height+(Frames>1?"  ·  "+Frames+Ui.T(" 帧"):"");
    }

    internal sealed class TexturePack : IDisposable
    {
        const int Header=26;
        readonly byte[] head=new byte[Header];
        readonly Dictionary<ushort,string> stamps=new Dictionary<ushort,string>();
        FileStream volume;
        ushort current;
        internal readonly Entry Source;
        internal readonly List<TextureItem> Largest=new List<TextureItem>(8);
        internal long Bytes;
        internal int Count, High, Ultra, Unknown, Animations, Longest;
        internal string Problem="";
        internal bool CanDisable => Problem==""&&!Source.ProtectTextures&&Source.Switchable&&Source.SwitchState==true&&
            Source.Enabled==true&&Source.ActionName!=""&&!BatchChanges.DependencyOnly(Source);
        internal TexturePack(Entry source){Source=source;}
        public string Title=>Source.DisplayName;
        internal static string Size(long n)=>DeskIndex.Size(n).Replace(" KB"," KiB").Replace(" MB"," MiB").Replace(" GB"," GiB").Replace(" TB"," TiB");
        public string Amount=>Problem==""?Size(Bytes):"—";
        public string Caption=>(Source.Enabled==true?Ui.T("启用"):Source.Enabled==false?Ui.T("停用"):Ui.T("开关未知"))+
            (Problem!=""?Ui.T("   ·   读取失败"):"   ·   "+Count+Ui.T(" 张")+(Ultra>0?"   ·   "+Ultra+Ui.T(" 张 ≥ 4K"):High>0?"   ·   "+High+Ui.T(" 张 ≥ 2K"):"")+(Unknown>0?"   ·   "+Unknown+Ui.T(" 张未知"):""));
        bool chosen;
        public bool Chosen {get=>chosen;set{if(chosen==value||value&&!Available)return;chosen=value;Changed?.Invoke();}}
        public bool Available {get;internal set;}
        public string ActionHint=>Available?Ui.T("加入停用预览"):Problem!=""?Ui.T("无法读取包索引，请先重新扫描。"):
            Source.ProtectTextures?Ui.T("地图或整包资源受保护。请从内容库核对整套文件，贴图排查不会停用它。"):
            Source.Enabled==false?Ui.T("这个模组已停用。"):!string.IsNullOrWhiteSpace(Source.BlockReason)?Source.BlockReason:
            !CanDisable?Ui.T("当前无法安全切换这个模组。"):Ui.T("仅查看。请在游戏退出且内容库可写时预览停用。");
        internal Action Changed;
        public void Dispose(){if(volume!=null){volume.Dispose();volume=null;}}
        string Part(ushort number)
        {
            string file=Source.Path;
            if(!file.EndsWith("_dir.vpk",StringComparison.OrdinalIgnoreCase)||number>999)return null;
            return file.Substring(0,file.Length-7)+number.ToString("000",System.Globalization.CultureInfo.InvariantCulture)+".vpk";
        }
        FileStream OpenPart(ushort number)
        {
            if(volume!=null&&number==current)return volume;
            string path=Part(number),stamp;
            if(path==null)return null;
            if(!stamps.TryGetValue(number,out stamp))
            {
                if(!File.Exists(path)||!Library.Plain(path)){stamps[number]=null;return null;}
                stamps[number]=stamp=SafeFiles.Stamp(path);
            }
            if(stamp==null)return null;
            Dispose();
            if(SafeFiles.Stamp(path)!=stamp)throw new InvalidDataException(Ui.T("分卷已发生变化，请重新扫描。"));
            current=number;
            return volume=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        }
        bool ReadHeader(byte[] tree,int at,ushort preload,Stream file,long start,ushort archive,uint offset,uint length)
        {
            long bytes=(long)preload+length;
            if(bytes<=64)return false;
            int copied=Math.Min((int)preload,Header);
            Buffer.BlockCopy(tree,at,head,0,copied);
            if(archive!=0x7fff&&length>0)
            {
                file=OpenPart(archive);start=0;
                if(file==null||start+offset+length>file.Length)return false;
            }
            if(copied<Header)
            {
                file.Position=start+offset;
                while(copied<Header)
                {
                    int n=file.Read(head,copied,Header-copied);
                    if(n<=0)return false;
                    copied+=n;
                }
            }
            // Valve Source SDK, public/vtf/vtf.h, little endian PC header v7.
            uint minor=BitConverter.ToUInt32(head,8),size=BitConverter.ToUInt32(head,12);
            return BitConverter.ToUInt32(head,0)==0x00465456 && BitConverter.ToUInt32(head,4)==7 &&
                minor<=5 && size>=(minor>=3?80:minor==2?65:64) && size<bytes &&
                BitConverter.ToUInt16(head,16)!=0 && BitConverter.ToUInt16(head,18)!=0 && BitConverter.ToUInt16(head,24)!=0;
        }
        internal void Add(string key,byte[] tree,int at,ushort preload,Stream file,long start,ushort archive,uint offset,uint length)
        {
            ++Count;
            long size=(long)preload+length;
            Bytes+=size;
            int w=0,h=0,frames=0;
            if(ReadHeader(tree,at,preload,file,start,archive,offset,length))
            {
                w=BitConverter.ToUInt16(head,16);h=BitConverter.ToUInt16(head,18);frames=BitConverter.ToUInt16(head,24);
                int side=Math.Max(w,h);
                Longest=Math.Max(Longest,side);
                if(side>=2048)++High;
                if(side>=4096)++Ultra;
                if(frames>1)++Animations;
            }
            else ++Unknown;
            if(Largest.Count==8&&Largest[7].Bytes>=size)return;
            int place=Largest.FindIndex(x=>x.Bytes<size);
            if(Largest.Count==8)Largest.RemoveAt(7);
            Largest.Insert(place<0?Largest.Count:place,new TextureItem{Member=Library.Clean(key,360),Bytes=size,Width=w,Height=h,Frames=frames});
        }
        internal void Check()
        {
            if(SafeFiles.Stamp(Source.Path)!=Source.Stamp)throw new InvalidDataException(Ui.T("文件已更新，请重新扫描。"));
            foreach(var pair in stamps)
                if(pair.Value!=null&&SafeFiles.Stamp(Part(pair.Key))!=pair.Value)
                    throw new InvalidDataException(Ui.T("分卷已更新，请重新扫描。"));
        }
    }

    internal static class TextureReview
    {
        internal static TexturePack[] Read(ScanResult scan,CancellationToken token,IProgress<string> progress=null)
        {
            token.ThrowIfCancellationRequested();
            var targets=scan.Items.Where(e=>e.AddonKey!=""&&e.Path.EndsWith(".vpk",StringComparison.OrdinalIgnoreCase)).ToArray();
            var rows=new List<TexturePack>();
            long last=0;
            for(int i=0;i<targets.Length;++i)
            {
                token.ThrowIfCancellationRequested();
                var entry=targets[i];
                if(progress!=null&&(i==0||DateTime.UtcNow.Ticks-last>TimeSpan.TicksPerMillisecond*150))
                {
                    last=DateTime.UtcNow.Ticks;
                    progress.Report(Ui.T("读取贴图头   ")+(i+1)+" / "+targets.Length+"     "+Path.GetFileName(entry.Path));
                }
                try
                {
                    using(var pack=new TexturePack(entry))
                    {
                        pack.Check();
                        Vpk.Read(entry.Path,token,null,pack);
                        pack.Check();
                        if(pack.Count!=0)rows.Add(pack);
                    }
                }
                catch(OperationCanceledException){throw;}
                catch(Exception ex)when(ex is IOException||ex is InvalidDataException||ex is UnauthorizedAccessException||
                    ex is ArgumentException||ex is NotSupportedException||ex is System.Security.SecurityException)
                {rows.Add(new TexturePack(entry){Problem=Library.Clean(ex.Message,240)});}
            }
            token.ThrowIfCancellationRequested();
            return rows.OrderByDescending(x=>x.Bytes).ThenBy(x=>x.Source.AddonKey,Library.Ignore).ToArray();
        }
    }
}
