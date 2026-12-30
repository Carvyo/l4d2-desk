using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace L4D2Desk
{
    // A public individual desktop account. A live server's #userid is not an account ID.
    internal sealed class SteamIdentity
    {
        internal const ulong IndividualBase=76561197960265728UL;
        static readonly CultureInfo Invariant=CultureInfo.InvariantCulture;
        static readonly Regex SteamTwo=new Regex(@"\A(?:STEAM_[01]:)?([01]):(0|[1-9][0-9]{0,9})\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex SteamThree=new Regex(@"\A\[U:1:([1-9][0-9]{0,9})\]\z",RegexOptions.CultureInvariant);
        static readonly Regex Number=new Regex(@"\A[1-9][0-9]{0,16}\z",RegexOptions.CultureInvariant);
        static readonly Regex Profile=new Regex(@"\Ahttps://steamcommunity\.com/profiles/([1-9][0-9]{16})/?\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        internal readonly uint Id;
        internal string Account=>Id.ToString(Invariant);
        internal string Steam2=>"STEAM_1:"+(Id%2).ToString(Invariant)+":"+(Id/2).ToString(Invariant);
        internal string Steam3=>"[U:1:"+Account+"]";
        internal string Steam64=>(IndividualBase+Id).ToString(Invariant);
        internal string Mask=>"•••• "+Steam64.Substring(Steam64.Length-4);
        internal bool Current,Played;
        internal string Hint=>Current?Ui.T("Steam 当前账号"):Played?Ui.T("有 L4D2 记录"):Ui.T("本机 Steam 目录");
        public override string ToString()=>Hint+"    "+Mask;
        private SteamIdentity(uint value){Id=value;}
        internal static SteamIdentity From(ulong number)=>number>0 && number<UInt32.MaxValue?new SteamIdentity((uint)number):null;
        internal static SteamIdentity Parse(string input,bool config=false)
        {
            string s=(input??"").Trim();
            if(s.Length<1 || s.Length>128)return null;
            var shortId=SteamTwo.Match(s);
            if(shortId.Success)
            {
                ulong twice=ulong.Parse(shortId.Groups[2].Value,Invariant)*2UL;
                return From(twice+(shortId.Groups[1].Value=="1"?1UL:0UL));
            }
            var third=SteamThree.Match(s);
            if(third.Success)return From(ulong.Parse(third.Groups[1].Value,Invariant));
            if(config)return null;
            var profile=Profile.Match(s);
            if(profile.Success)s=profile.Groups[1].Value;
            if(!Number.IsMatch(s))return null;
            ulong value=ulong.Parse(s,Invariant);
            return s.Length<=10?From(value):value>IndividualBase?From(value-IndividualBase):null;
        }
    }

    internal sealed class LocalSteam
    {
        internal readonly List<SteamIdentity> Accounts=new List<SteamIdentity>();
        internal string Status="";
        bool uncertain;
        internal SteamIdentity Suggested=>Accounts.FirstOrDefault(x=>x.Current) ??
            (!uncertain && Accounts.Count==1 && Accounts[0].Played?Accounts[0]:null);
        // Examine only numeric directory names and the presence of the L4D2 app directory.
        // No loginusers.vdf, account names, saves, login material, network requests or writes.
        internal static LocalSteam Discover()
        {
            string steam="";
            uint active=0;
            try
            {
                const string key=@"HKEY_CURRENT_USER\Software\Valve\Steam";
                steam=(Registry.GetValue(key,"SteamPath","") as string ?? "").Replace('/','\\');
                object hint=Registry.GetValue(key+@"\ActiveProcess","ActiveUser",0);
                var clients=Process.GetProcessesByName("steam");
                try
                {
                    if(clients.Length>0 && hint is int)active=unchecked((uint)(int)hint);
                }
                finally{foreach(var p in clients)p.Dispose();}
            }
            catch(Exception){/* A folder scan or manual paste still works without registry access. */}
            return Inspect(steam,active);
        }
        internal static LocalSteam Inspect(string steam,uint active)
        {
            var result=new LocalSteam();
            try
            {
                if(string.IsNullOrWhiteSpace(steam) || !Regex.IsMatch(steam,@"\A[A-Za-z]:\\") ||
                    steam.IndexOf(':',2)>=0 || !Library.Plain(steam))throw new IOException();
                string directory=Path.Combine(steam,"userdata");
                SafeFiles.Dir(directory);
                bool limited=false;
                foreach(var dir in Directory.EnumerateDirectories(directory))
                {
                    string name=Path.GetFileName(dir);
                    if(!Regex.IsMatch(name,@"\A[1-9][0-9]{0,9}\z"))continue;
                    var id=SteamIdentity.Parse(name);
                    if(id==null || !Library.Plain(dir))continue;
                    string app=Path.Combine(dir,"550");
                    id.Played=Directory.Exists(app) && Library.Plain(app);
                    id.Current=active==id.Id;
                    if(result.Accounts.Count==128){limited=true;break;}
                    result.Accounts.Add(id);
                }
                result.Accounts.Sort((a,b)=>a.Current!=b.Current?b.Current.CompareTo(a.Current):
                    a.Played!=b.Played?b.Played.CompareTo(a.Played):a.Id.CompareTo(b.Id));
                result.uncertain=active!=0 && !result.Accounts.Any(x=>x.Current);
                if(result.uncertain)result.Status=Ui.T("当前账号未匹配，请手动核对。");
                else if(limited)result.Status=Ui.T("候选账号较多，仅列出前 128 项。请核对或手动填写。");
                else if(result.Accounts.Any(x=>x.Current))result.Status=Ui.T("按本机 Steam 运行信息匹配，请核对账号。");
                else if(result.Accounts.Count==1 && result.Accounts[0].Played)
                    result.Status=Ui.T("有 L4D2 记录，当前登录状态未知。");
                else if(result.Accounts.Count!=0)result.Status=Ui.T("从本机记录中选择要用的账号。");
                else result.Status=Ui.T("未找到本机账号，可手动输入 Steam ID。");
            }
            catch(Exception)
            {
                result.Accounts.Clear();
                result.Status=Ui.T("未读取到 Steam 目录，可手动输入。");
            }
            return result;
        }
    }
}
