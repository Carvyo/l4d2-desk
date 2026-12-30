using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    // Estimate file payloads, not final folder sizes. Include the extra copies needed for rollback.
    internal sealed class Storage
    {
        readonly long game,backup,recovery;
        internal Storage(IEnumerable<Change> items,bool undo)
        {
            checked
            {
                foreach(var c in items)
                {
                    Assert(c.Size>=0,Ui.T("无法确认文件大小，请重新扫描。"));
                    if(undo)
                    {
                        if(c.Addition)backup+=c.Size;
                        else if(c.Updating || c.Removing)game+=c.Size;
                    }
                    else
                    {
                        if(!c.Addition)backup+=c.Size+(c.ProtectedBackup?8192:0);
                        else {game+=c.Size;recovery+=c.Size;}
                        if(c.Updating)game+=c.Bytes.LongLength;
                    }
                }
            }
        }
        internal string Summary=>string.Join("    ·    ",new[]{
            game==0?"":Ui.T("写入游戏约 ")+DeskIndex.Size(game),
            backup==0?"":Ui.T("备份原文件约 ")+DeskIndex.Size(backup),
            recovery==0?"":Ui.T("撤销时另需约 ")+DeskIndex.Size(recovery)
        }.Where(x=>x!=""));
        internal void Verify(string root,string home,Func<string,long> available=null)
        {
            var need=new Dictionary<string,long>(Library.Ignore);
            string first=Path.GetPathRoot(root),second=Path.GetPathRoot(home);
            need[first]=game;
            long previous;
            need.TryGetValue(second,out previous);
            need[second]=checked(previous+backup+recovery);
            foreach(var pair in need)
            {
                if(pair.Value==0)continue;
                long free=available==null?new DriveInfo(pair.Key).AvailableFreeSpace:available(pair.Key);
                Assert(free>=pair.Value,Ui.T("磁盘 ")+pair.Key+Ui.T(" 可用空间不足。含备份及回退预留，约需 ")+DeskIndex.Size(pair.Value)+Ui.T("，剩余 ")+DeskIndex.Size(free)+Ui.T("。"));
            }
        }
    }
}
