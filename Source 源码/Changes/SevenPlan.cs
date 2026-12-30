using System.Collections.Generic;
using System.IO;
using System.Threading;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    internal sealed partial class ArchiveInput
    {
        ChangePlan SevenPlan(ScanResult scan,string path,CancellationToken token)
        {
            // Keep the download read-locked through both passes and the preview hash.
            // Validate the entire directory before copying any member of a solid archive.
            using(var input=File.OpenRead(path))
            {
                var rows=new List<Member>();
                Visit(input,token,(name,length,copy)=>{
                    var row=new Member {Name=name.Replace('\\','/'),Leaf=Path.GetFileName(name),Length=length};
                    SelectMember(row);
                    rows.Add(row);
                },standalone:true);
                var batch=PrepareStaging(rows,token);
                int index=0;
                string mismatch=Ui.English?"The 7Z directory changed during preview. Try again.":"预览期间 7Z 目录已变化，请重试。";
                Visit(input,token,(name,length,copy)=>{
                    Assert(index<rows.Count,mismatch);
                    var row=rows[index++];
                    Assert(row.Name==name.Replace('\\','/') && row.Length==length,mismatch);
                    if(row.Selected)StageFile(row,copy);
                },standalone:true);
                Assert(index==rows.Count,mismatch);
                return FinishArchive(scan,path,batch,token);
            }
        }
    }
}
