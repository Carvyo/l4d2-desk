#if VERIFICATION
using System;
using System.Globalization;
using System.IO;

namespace L4D2Desk
{
    // Use synthetic API responses only. No UI, settings, files or network requests.
    internal static class UpdateChecks
    {
        const string Releases="https://github.com/Carvyo/l4d2-desk/releases/";
        const string Tag="v12.34.56";
        const string Chinese="L4D2Desk-12.34.56-win-x64.zip";
        const string English="L4D2Desk-12.34.56-win-x64-en.zip";
        const string Download=Releases+"download/"+Tag+"/";
        const string Hex="0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
        const string Digest="sha256:"+Hex;
        static int checks;

        static void Check(bool ok,string name)
        {
            if(!ok)throw new InvalidOperationException("FAIL "+name);
            checks++;
            Console.WriteLine("PASS "+name);
        }
        static string Release(string tag,params string[] assets)=>
            "{\"tag_name\":\""+tag+"\",\"draft\":false,\"prerelease\":false,"+
            "\"html_url\":\"https://example.invalid/release\",\"body\":\"  测试\\nNotes  \","+
            "\"assets\":["+string.Join(",",assets)+"]}";
        static string Asset(string name,string url,string digest=Digest,long size=4096,string state="uploaded")=>
            "{\"name\":\""+name+"\",\"state\":\""+state+"\",\"size\":"+size.ToString(CultureInfo.InvariantCulture)+
            (digest==null?"":",\"digest\":\""+digest+"\"")+",\"browser_download_url\":\""+url+"\"}";

        static void RejectRelease(string json,string name)
        {
            try { DeskRelease.Parse(json,false); }
            catch(InvalidDataException) { Check(true,name);return; }
            throw new InvalidOperationException("Unexpected release accepted: "+name);
        }
        static void Versions()
        {
            var current=DeskRelease.Current;
            var assembly=typeof(UpdateChecks).Assembly.GetName().Version;
            Check(current.ToString()==assembly.ToString(3) && current.Revision==-1,"three-part application version");
            Check(!DeskRelease.Parse(Release("v"+current),false).IsNewer,"same version");
            Check(!DeskRelease.Parse(Release("v0.0.0"),true).IsNewer,"older release");
            foreach(var next in new[]{
                new Version(current.Major+1,0,0),new Version(current.Major,current.Minor+1,0),
                new Version(current.Major,current.Minor,current.Build+1)})
                Check(DeskRelease.Parse(Release("v"+next),false).IsNewer,"newer version "+next);
            var plain=DeskRelease.Parse(Release("12.34.56",Asset(Chinese,Releases+"download/12.34.56/"+Chinese)),false);
            Check(plain.Version==new Version(12,34,56) && plain.CanDownload &&
                plain.Page==Releases+"tag/12.34.56","unprefixed tag preserves its exact download path");
            Check(DeskRelease.Parse(Release("v1.10.0"),false).Version>DeskRelease.Parse(Release("v1.9.99"),false).Version,
                "numeric minor version comparison");
            foreach(string tag in new[]{"v1.2","v1.2.3.4","v01.2.3","v1.2.3-beta","v1.2.3/extra","v1.2.3\\n"})
                RejectRelease(Release(tag),"invalid version "+tag);
            RejectRelease(Release(Tag).Replace("\"draft\":false","\"draft\":true"),"draft");
            RejectRelease(Release(Tag).Replace("\"prerelease\":false","\"prerelease\":true"),"prerelease");
            RejectRelease(Release(Tag).Replace("\"draft\":false,",""),"missing draft status");
            RejectRelease(Release(Tag).Replace("\"prerelease\":false,",""),"missing prerelease status");
            RejectRelease(Release(Tag).Replace("Notes",new string('中',350000)),"UTF-8 response exceeds 1 MiB");
        }

        static void Packages()
        {
            string zh=Asset(Chinese,Download+Chinese);
            string en=Asset(English,Download+English,"sha256:"+new string('B',64),8192);
            string json=Release(Tag,en,"null",zh);
            var chinese=DeskRelease.Parse(json,false);
            var english=DeskRelease.Parse(json,true);
            Check(chinese.CanDownload && chinese.FileName==Chinese && chinese.Size==4096 &&
                string.Equals(chinese.Sha256,Hex,StringComparison.OrdinalIgnoreCase),"Simplified Chinese ZIP and digest");
            Check(english.CanDownload && english.FileName==English && english.Size==8192 &&
                string.Equals(english.Sha256,new string('b',64),StringComparison.OrdinalIgnoreCase),"English ZIP and digest");
            Check(english.Page==Releases+"tag/"+Tag && english.Notes=="测试\nNotes",
                "fixed repository page and multilingual notes");
            Check(!DeskRelease.Parse(Release(Tag,zh),true).CanDownload,"no fallback to Chinese ZIP");
            Check(!DeskRelease.Parse(Release(Tag,en),false).CanDownload,"no fallback to English ZIP");
            Check(!DeskRelease.Parse(Release(Tag),false).CanDownload,"empty asset list");
            Check(!DeskRelease.Parse(Release(Tag).Replace(",\"assets\":[]",""),true).CanDownload,"missing assets");
            Check(!DeskRelease.Parse(Release(Tag,zh,zh),false).CanDownload,"ambiguous duplicate file name");
            Check(!DeskRelease.Parse(Release(Tag,Asset("../"+Chinese,Download+Chinese)),false).CanDownload,
                "asset name must match exactly");
            foreach(string url in new[]{
                Download+English,Download+"../"+Chinese,Download+"%2e%2e/"+Chinese,Download+Chinese+"?extra=1",
                Download+Chinese+"#other",Releases+"download/v12.34.55/"+Chinese,
                Download.Replace("/Carvyo/","/another/")+Chinese,Download.Replace("https:","http:")+Chinese,
                Download.Replace("github.com","github.com.example.invalid")+Chinese,
                Download.Replace("github.com","github.com@example.invalid")+Chinese})
                Check(!DeskRelease.Parse(Release(Tag,Asset(Chinese,url)),false).CanDownload,"reject asset URL "+url);
            foreach(string digest in new[]{null,"","sha512:"+Hex,Digest.Substring(0,Digest.Length-1),Digest+"0","sha256:"+new string('g',64)})
                Check(!DeskRelease.Parse(Release(Tag,Asset(Chinese,Download+Chinese,digest)),false).CanDownload,
                    "reject digest "+(digest??"(missing)"));
            Check(!DeskRelease.Parse(Release(Tag,Asset(Chinese,Download+Chinese,state:"new")),false).CanDownload,
                "asset upload incomplete");
            foreach(long bytes in new long[]{-1,0,134217729})
                Check(!DeskRelease.Parse(Release(Tag,Asset(Chinese,Download+Chinese,size:bytes)),false).CanDownload,
                    "reject size "+bytes);
            Check(DeskRelease.Parse(Release(Tag,Asset(Chinese,Download+Chinese,size:134217728)),false).CanDownload,
                "128 MiB boundary");
        }

        static void Redirects()
        {
            const string host="release-assets.githubusercontent.com";
            const string folder="https://"+host+"/github-production-release-asset/1517341774/";
            const string id="12345678-1234-4567-8123-123456789abc";
            const string url=folder+id+"?fixture=1&name=package.zip";
            Check(DeskRelease.AllowedRedirect(new Uri(url)),"release storage URL with query");
            Check(!DeskRelease.AllowedRedirect(null) && !DeskRelease.AllowedRedirect(new Uri("files/a.zip",UriKind.Relative)),
                "missing or relative redirect");
            foreach(string target in new[]{
                url.Replace("https:","http:"),url.Replace(host,host+".example.invalid"),
                url.Replace(host,host+"@example.invalid"),url.Replace(host,host+":8443"),
                url.Replace("1517341774","1517341775"),url.Replace("github-production-release-asset","other"),
                folder+"not-a-guid",folder+id+"/more",folder+"../1517341774/"+id,url+"#fragment"})
                Check(!DeskRelease.AllowedRedirect(new Uri(target)),"reject redirect "+target);
        }

        static int Main()
        {
            try
            {
                Versions();
                Packages();
                Redirects();
                Console.WriteLine("UPDATE CHECKS PASS "+checks);
                return 0;
            }
            catch(Exception ex){Console.WriteLine(ex);return 1;}
        }
    }
}
#endif
