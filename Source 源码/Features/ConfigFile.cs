using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    internal sealed class Option
    {
        public string Key {get; set;}
        public string Description {get; set;}
        public string Current {get; set;}
        public string Draft {get; set;}
        public string Default {get; set;}
        public string Min {get; set;}
        public string Max {get; set;}
        public bool Integer {get;set;}
        public int Offset;
        internal readonly List<string> OtherSources=new List<string>();
        public bool Changed=>Draft!=Current;
        public string Condition => (Integer?Ui.T("整数"):Ui.T("数值"))+
            (Min=="" && Max==""?"":"    "+(Min==""?Ui.T("不限"):Min)+"  –  "+(Max==""?Ui.T("不限"):Max))+
            (Default==""?"":Ui.T("    ·    默认 ")+Default);
        public string Label
        {
            get
            {
                string title=Description.Split('\n','?','？','。')[0].Trim().TrimEnd('.');
                if(title=="" || title.StartsWith("1 ="))return Key;
                return title;
            }
        }
        static decimal Parse(string s)=>decimal.Parse(s,NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture);
        public static bool Numeric(string value)=>value!=null && Regex.IsMatch(value,@"\A-?\d{1,10}(?:\.\d{1,8})?\z",RegexOptions.ECMAScript);
        public static string Number(string value)=>Numeric(value)?Parse(value).ToString("0.########",CultureInfo.InvariantCulture):"";
        internal static string Intersect(string first,string second,bool lower)
        {
            if(first=="")return second;
            if(second=="")return first;
            return (lower?Parse(first)>=Parse(second):Parse(first)<=Parse(second))?first:second;
        }
        internal bool EmptyRange
        {
            get
            {
                decimal low=Min==""?int.MinValue:Math.Max(int.MinValue,Parse(Min));
                decimal high=Max==""?int.MaxValue:Math.Min(int.MaxValue,Parse(Max));
                return Integer?decimal.Ceiling(low)>decimal.Floor(high):low>high;
            }
        }
        public string Problem(string value)
        {
            if(!Numeric(value))return Ui.T("请使用普通数字，小数部分最多 8 位");
            decimal d=Parse(value);
            if(Integer && value.Contains("."))return Ui.T("请输入整数");
            if(d>int.MaxValue || d<int.MinValue)return Ui.T("超出可用的数值范围");
            if(Min!="" && d<Parse(Min))return Ui.T("不能小于 ")+Min;
            if(Max!="" && d>Parse(Max))return Ui.T("不能大于 ")+Max;
            return "";
        }
    }
    internal sealed class ConfigFile
    {
        const string Base=@"left4dead2\cfg\sourcemod\";
        // Only known numeric gameplay ConVars. No text commands, operator settings or credentials.
        static readonly Dictionary<string,string> Schema=new Dictionary<string,string>(Library.Ignore) {
            {"bots.cfg", "Bot 与玩家加入|bots_give_slot0 bots_give_slot1 bots_give_slot2 bots_give_slot3 bots_give_slot4 bots_give_time bots_give_type bots_join_flags bots_join_limit bots_join_respawn bots_limit bots_spec_notify"},
            {"l4d_explosion_announcer.cfg", "爆炸物提示|l4d_explosion_announcer_barricadegascan l4d_explosion_announcer_enable l4d_explosion_announcer_fireworkscrate l4d_explosion_announcer_fuelbarrel l4d_explosion_announcer_gascan l4d_explosion_announcer_gaspump l4d_explosion_announcer_oildrumexplosive l4d_explosion_announcer_oxygentank l4d_explosion_announcer_propanecanister l4d_explosion_announcer_self l4d_explosion_announcer_spam_protection l4d_explosion_announcer_spam_type_check l4d_explosion_announcer_team"},
            {"l4d_throwable_announcer.cfg", "投掷物提示|l4d_throwable_announcer_enable l4d_throwable_announcer_fake_throw l4d_throwable_announcer_molotov l4d_throwable_announcer_pipebomb l4d_throwable_announcer_self l4d_throwable_announcer_team l4d_throwable_announcer_vomitjar"},
            {"l4d2_ammo_set.cfg", "后备弹药|l4d2_ammo_set_enabled_ammo_Ammosets l4d2_ammo_set_enabled_ammo_Ammosets_switch l4d2_ammo_set_enabled_ammo_assaultammo l4d2_ammo_set_enabled_ammo_autoshotgunammo l4d2_ammo_set_enabled_ammo_grenadelauncherammo l4d2_ammo_set_enabled_ammo_hotgunammo l4d2_ammo_set_enabled_ammo_huntingrifleammo l4d2_ammo_set_enabled_ammo_smgammo l4d2_ammo_set_enabled_ammo_sniperrifleammo"},
            {"l4d2_health_rewards.cfg", "击杀与救援回血|l4d2_health_Head_Boomer l4d2_health_Head_Charger l4d2_health_Head_Hunter l4d2_health_Head_Jockey l4d2_health_Head_Smoker l4d2_health_Head_Spitter l4d2_health_Head_Tank l4d2_health_Head_witch l4d2_health_Kill_Boomer l4d2_health_Kill_Charger l4d2_health_Kill_Hunter l4d2_health_Kill_Jockey l4d2_health_Kill_Smoker l4d2_health_Kill_Spitter l4d2_health_Kill_Tank l4d2_health_Kill_witch l4d2_health_defibrillator l4d2_health_healSuccess l4d2_health_oneshot_witch l4d2_health_reviveSuccess l4d2_health_survivorRescued l4d2_survivor_health_Limit"},
            {"l4d2_infected_hp.cfg", "特感血条|l4d2_infectedhp l4d2_infectedhp_a l4d2_infectedhp_bar l4d2_infectedhp_num l4d2_infectedhp_tank l4d2_infectedhp_type l4d2_infectedhp_witch l4d2_infectedhp_zmykey_boomer l4d2_infectedhp_zmykey_charger l4d2_infectedhp_zmykey_hunter l4d2_infectedhp_zmykey_jockey l4d2_infectedhp_zmykey_smoker l4d2_infectedhp_zmykey_spitter"},
            {"l4d2_M60_NoDrop_AmmoPile_patch.cfg", "M60 弹药修正|l4d2_M60_nodrop_ammopile_patch"},
            {"l4d2_more_medical.cfg", "医疗物资|l4d2_more_medical"},
            {"l4d2_player_status.cfg", "队友状态|l4d2_enabled_player_death l4d2_enabled_player_down l4d2_enabled_player_grab"},
            {"l4d2_tank_announce.cfg", "坦克与女巫|l4d2_tank_Switch l4d2_tank_health l4d2_tank_minimum l4d2_tank_prompt l4d2_witch_Switch l4d2_witch_health l4d2_witch_minimum"},
            {"LMC_Black_and_White_Notifier.cfg","黑白提示与发光|lmc_blackandwhite lmc_glow lmc_glowflash lmc_glowrange lmc_hintrange lmc_hinttime lmc_noticetype lmc_teamnoticetype"},
            {"LMCCore.cfg","幸存者模型显示|lmc_aggressive_model_checks"},
            {"basevotes.cfg","管理投票与封禁|sm_vote_ban sm_vote_kick sm_vote_map sm_voteban_time"},
            {"funvotes.cfg","趣味投票门槛|sm_vote_alltalk sm_vote_burn sm_vote_ff sm_vote_gravity sm_vote_slay"},
            {"funcommands.cfg","管理员指令效果|sm_beacon_radius sm_burn_duration sm_firebomb_mode sm_firebomb_radius sm_firebomb_ticks sm_freeze_duration sm_freezebomb_mode sm_freezebomb_radius sm_freezebomb_ticks sm_timebomb_mode sm_timebomb_radius sm_timebomb_ticks"},
            {"left4dhooks.cfg","Left 4 DHooks 附加内容|l4d2_addons_eclipse"},
            {"WeaponHandling.cfg", "武器操作|wh_deploy_animation_speed wh_double_pistol_cycle_rate wh_use_incap_cycle_cvar"}
        };
        static readonly Dictionary<string,string> Limits=new Dictionary<string,string>(Library.Ignore) {
            {"l4d2_addons_eclipse","-1 1"},{"sm_firebomb_mode","0 2"},{"sm_freezebomb_mode","0 2"},{"sm_timebomb_mode","0 2"},
            {"sm_voteban_time","0 "},
            {"bots_limit","1 31"},{"bots_join_limit","-1 31"},{"bots_join_flags","0 3"},{"bots_join_respawn","-1 1"},
            {"bots_give_slot0","0 131071"},{"bots_give_slot1","0 131071"},{"bots_give_slot2","0 7"},{"bots_give_slot3","0 15"},
            {"bots_give_slot4","0 3"},{"bots_give_time","0 1"},{"bots_give_type","0 2"},{"bots_spec_notify","0 3"},
            {"l4d2_infectedhp_bar","10 200"},{"l4d2_ammo_set_enabled_ammo_Ammosets","0 1"},{"l4d2_ammo_set_enabled_ammo_Ammosets_switch","0 2"}
        };
        static readonly Dictionary<string,string> DecimalLimits=new Dictionary<string,string>(Library.Ignore) {
            {"sm_vote_ban","0.05 1"},{"sm_vote_kick","0.05 1"},{"sm_vote_map","0.05 1"},{"sm_vote_alltalk","0.05 1"},
            {"sm_vote_burn","0.05 1"},{"sm_vote_ff","0.05 1"},{"sm_vote_gravity","0.05 1"},{"sm_vote_slay","0.05 1"},
            {"sm_beacon_radius","50 1500"},{"sm_burn_duration","0.5 20"},{"sm_freeze_duration","1 120"},
            {"sm_firebomb_radius","50 3000"},{"sm_freezebomb_radius","50 3000"},{"sm_timebomb_radius","50 3000"},
            {"sm_firebomb_ticks","5 120"},{"sm_freezebomb_ticks","5 120"},{"sm_timebomb_ticks","5 120"}
        };
        static readonly Dictionary<string,string> Labels=new Dictionary<string,string>(Library.Ignore) {
            {"l4d2_addons_eclipse",Ui.T("服务器加载附加内容的方式")},
            {"sm_vote_ban",Ui.T("投票封禁所需的赞成比例")},{"sm_vote_kick",Ui.T("投票踢出所需的赞成比例")},
            {"sm_vote_map",Ui.T("投票换图所需的赞成比例")},{"sm_voteban_time",Ui.T("投票封禁时长（分钟，0 为永久封禁）")},
            {"sm_vote_alltalk",Ui.T("投票切换全员语音的赞成比例")},{"sm_vote_burn",Ui.T("投票点燃玩家的赞成比例")},
            {"sm_vote_ff",Ui.T("投票切换友军伤害的赞成比例")},{"sm_vote_gravity",Ui.T("投票修改重力的赞成比例")},{"sm_vote_slay",Ui.T("投票处决玩家的赞成比例")},
            {"sm_beacon_radius",Ui.T("信标光环半径")},{"sm_burn_duration",Ui.T("燃烧持续时间（秒）")},{"sm_freeze_duration",Ui.T("冰冻持续时间（秒）")},
            {"sm_firebomb_mode",Ui.T("燃烧炸弹影响对象")},{"sm_firebomb_radius",Ui.T("燃烧炸弹半径")},{"sm_firebomb_ticks",Ui.T("燃烧炸弹倒计时（秒）")},
            {"sm_freezebomb_mode",Ui.T("冰冻炸弹影响对象")},{"sm_freezebomb_radius",Ui.T("冰冻炸弹半径")},{"sm_freezebomb_ticks",Ui.T("冰冻炸弹倒计时（秒）")},
            {"sm_timebomb_mode",Ui.T("定时炸弹影响对象")},{"sm_timebomb_radius",Ui.T("定时炸弹半径")},{"sm_timebomb_ticks",Ui.T("定时炸弹倒计时（秒）")},
            {"lmc_aggressive_model_checks",Ui.T("强制显示基础模型（关闭时使用兼容模式）")},
            {"lmc_noticetype",Ui.T("黑白通知方式")},{"lmc_teamnoticetype",Ui.T("黑白通知对象")},{"lmc_hinttime",Ui.T("通知时长（秒）")},
            {"lmc_blackandwhite",Ui.T("幸存者黑白提示")},{"lmc_glow",Ui.T("黑白状态发光")},{"lmc_glowrange",Ui.T("发光可视距离")},
            {"lmc_glowflash",Ui.T("低于该血量时光环闪烁")},{"lmc_hintrange",Ui.T("提示消息的可见距离")},
            {"bots_give_time",Ui.T("发放装备的时机")},{"bots_give_type",Ui.T("发放装备的依据")},{"bots_join_respawn",Ui.T("无存活 Bot 时复活新加入的玩家")},{"bots_spec_notify",Ui.T("旁观者加入提示")},
            {"wh_deploy_animation_speed",Ui.T("切换武器时的部署动画速度")},{"wh_double_pistol_cycle_rate",Ui.T("双持手枪射速")},{"wh_use_incap_cycle_cvar",Ui.T("倒地时使用独立射速")},
            {"bots_limit",Ui.T("开局 Bot 数量")},{"bots_join_limit",Ui.T("加入生还者的人数上限")},{"bots_join_flags",Ui.T("额外玩家加入方式")},
            {"bots_give_slot0",Ui.T("随机主武器")},{"bots_give_slot1",Ui.T("随机副武器")},{"bots_give_slot2",Ui.T("随机投掷物")},{"bots_give_slot3",Ui.T("随机医疗品")},{"bots_give_slot4",Ui.T("随机急救药品")}
        };

        public string Title {get;private set;}
        public string File {get;private set;}
        public string Relative=>Base+File;
        public string Summary=>Options.Count+Ui.T(" 项参数");
        public readonly List<Option> Options=new List<Option>();
        public int Changed=>Options.Count(x=>x.Changed);
        internal string Stamp;
        internal readonly List<string> Conflicts=new List<string>();
        internal string[] Repeated=Array.Empty<string>();
        string body;
        Encoding codec;
        byte[] header;
        public override string ToString()=>Title;
        internal static bool Allowed(string key)=>key!=null && key.StartsWith(Base,StringComparison.OrdinalIgnoreCase) && Schema.ContainsKey(key.Substring(Base.Length));
        static readonly Regex Field=new Regex(@"^[ \t]*([A-Za-z0-9_]+)[ \t]+""(-?[0-9]{1,10}(?:\.[0-9]{1,8})?)""[ \t]*(?://.*)?$");
        // Recognize the declaration before validating its value. A broken or
        // unquoted bound must not silently disappear into the description.
        static readonly Regex Meta=new Regex(@"^(Default|Minimum|Maximum)[ \t]*:(.*)$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        byte[] Encode(string value)=>header.Concat(codec.GetBytes(value)).ToArray();
        internal static ConfigFile Parse(string file,byte[] raw)
        {
            Assert(Allowed(Base+file),Ui.T("只可编辑已识别的玩法配置。"));
            string[] parts=Schema[file].Split('|');
            var keys=new HashSet<string>(parts[1].Split(' '),Library.Ignore);
            var cfg=new ConfigFile {Title=Ui.T(parts[0]),File=file,Stamp=Hash(raw)};
            int n=raw.Length>=3 && raw[0]==239 && raw[1]==187 && raw[2]==191?3:0;
            cfg.header=raw.Take(n).ToArray();
            cfg.codec=new UTF8Encoding(false,true);
            try { cfg.body=cfg.codec.GetString(raw,n,raw.Length-n); }
            catch(DecoderFallbackException)
            {
                if(n!=0)throw;
                cfg.codec=Encoding.GetEncoding(936,EncoderFallback.ExceptionFallback,DecoderFallback.ExceptionFallback);
                cfg.body=cfg.codec.GetString(raw);
            }
            Assert(cfg.body.IndexOf('\0')<0 && raw.SequenceEqual(cfg.Encode(cfg.body)),Ui.T("无法无损识别配置编码，保留原文件。"));
            var notes=new List<string>();
            string def="",min="",max="";bool badBounds=false;
            var seen=new HashSet<string>(Library.Ignore);
            var repeated=new HashSet<string>(Library.Ignore);
            foreach(Match line in Regex.Matches(cfg.body,@"[^\r\n]+"))
            {
                var s=line.Value.Trim();
                if(s.StartsWith("//"))
                {
                    var comment=s.Substring(2).Trim();
                    Match meta=Meta.Match(comment);
                    if(meta.Success)
                    {
                        string value=meta.Groups[2].Value;
                        int suffix=value.IndexOf("//",StringComparison.Ordinal);
                        value=(suffix<0?value:value.Substring(0,suffix)).Trim();
                        if(value.Length>=2&&value[0]=='"'&&value[value.Length-1]=='"')
                            value=value.Substring(1,value.Length-2).Trim();
                        switch(meta.Groups[1].Value.ToLowerInvariant())
                        {
                            case "default": def=Option.Numeric(value)?value:"";break;
                            case "minimum": badBounds|=!Option.Numeric(value);min=Option.Intersect(min,Option.Number(value),true);break;
                            case "maximum": badBounds|=!Option.Numeric(value);max=Option.Intersect(max,Option.Number(value),false);break;
                        }
                    }
                    else if(comment!="" && comment!="-" && notes.Count<6 && !comment.StartsWith("This file") && !comment.StartsWith("ConVars for plugin"))
                        notes.Add(Library.Clean(comment,500));
                    continue;
                }
                Match start=Regex.Match(s,@"^(?:sm_cvar[ \t]+)?""?([a-zA-Z0-9_]+)",RegexOptions.IgnoreCase);
                if(start.Success && !seen.Add(start.Groups[1].Value))repeated.Add(start.Groups[1].Value);
                Match field=Field.Match(line.Value);
                if(field.Success && keys.Contains(field.Groups[1].Value))
                {
                    string key=field.Groups[1].Value,value=field.Groups[2].Value,range,label;
                    bool fixedLimits=Limits.TryGetValue(key,out range);
                    bool decimalLimits=!fixedLimits && DecimalLimits.TryGetValue(key,out range);
                    if(fixedLimits || decimalLimits)
                    {
                        var bounds=range.Split(' ');
                        min=Option.Intersect(min,bounds[0],true);
                        max=Option.Intersect(max,bounds[1],false);
                    }
                    if(Labels.TryGetValue(key,out label))notes.Insert(0,label);
                    var option=new Option { Key=key,Description=string.Join("\n",notes),Current=value,Draft=value,
                        Integer=fixedLimits || (!decimalLimits && !value.Contains(".") && !def.Contains(".") && !min.Contains(".") && !max.Contains(".")),
                        Min=min,Max=max,Default=def,Offset=line.Index+field.Groups[2].Index };
                    if(badBounds || option.EmptyRange)cfg.Conflicts.Add(key);
                    else cfg.Options.Add(option);
                }
                notes.Clear();def=min=max="";badBounds=false;
            }
            cfg.Repeated=repeated.Where(keys.Contains).ToArray();
            cfg.Options.RemoveAll(o=>repeated.Contains(o.Key));
            cfg.Options.Sort((x,y)=>(x.Key=="bots_limit"?-1:x.Offset).CompareTo(y.Key=="bots_limit"?-1:y.Offset));
            return cfg;
        }

        internal static void Scan(ScanResult scan,CancellationToken token)
        {
            foreach(string file in Schema.Keys)
            {
                token.ThrowIfCancellationRequested();
                string key=Base+file;
                if(!System.IO.File.Exists(Path.Combine(scan.Root,key)))continue;
                try
                {
                    var cfg=Parse(file,Read(Target(scan.Root,key),524288));
                    if(cfg.Options.Count>0)scan.Configs.Add(cfg);
                    if(cfg.Conflicts.Count>0)scan.Findings.Add(new Finding {Group=Ui.T("参数范围"),Level=1,Title=cfg.File+Ui.T(" 中的参数范围无效或冲突"),
                        SourcePath=Path.Combine(scan.Root,key),Body=string.Join("\n",cfg.Conflicts),Suggest=Ui.T("这些参数保持只读。请核对插件声明的上下限，再重新扫描。")});
                    if(cfg.Repeated.Length>0)scan.Findings.Add(new Finding {Group=Ui.T("配置重复"),Level=1,Title=cfg.File+Ui.T(" 内多次设置同名参数"),
                        SourcePath=Path.Combine(scan.Root,key),Body=string.Join("\n",cfg.Repeated),Suggest=Ui.T("这些参数已保留只读。请先核对重复设置的位置，再重新扫描。")});
                }
                catch(Exception ex) when(ex is ArgumentException || ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)
                {scan.Warnings.Add(Ui.T("配置仅供定位 · ")+file+"  "+ex.Message);}
            }
            CheckOtherSettings(scan,token);
        }
        // Only match standalone numeric assignments to managed cvars. Never log raw lines, secrets, or unrelated values.
        static readonly Regex Setting=new Regex(@"^[ \t]*(?:sm_cvar[ \t]+)?""?([a-z0-9_]{1,120})""?[ \t]+(?:""-?[0-9]{1,10}(?:\.[0-9]{1,8})?""|-?[0-9]{1,10}(?:\.[0-9]{1,8})?)[ \t]*(?://.*)?$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static void CheckOtherSettings(ScanResult scan,CancellationToken token)
        {
            if(scan.Configs.Count==0)return;
            var byName=scan.Configs.SelectMany(c=>c.Options.Select(o=>new {cfg=c,opt=o})).ToDictionary(x=>x.opt.Key,Library.Ignore);
            var files=new[]{@"left4dead2\cfg\autoexec.cfg",@"left4dead2\cfg\server.cfg",@"left4dead2\cfg\listenserver.cfg",Base+"sourcemod.cfg"}.Concat(Schema.Keys.Select(k=>Base+k));
            foreach(string rel in files)
            {
                token.ThrowIfCancellationRequested();
                if(!System.IO.File.Exists(Path.Combine(scan.Root,rel)))continue;
                try
                {
                    // Startup configs are read-only. SafeFiles.Read validates all ancestors without adding a write target.
                    string path=Path.Combine(scan.Root,rel);
                    var sources=new HashSet<string>(Library.Ignore);
                    using(var reader=new StringReader(Library.Decode(Read(path,524288)).TrimStart('\ufeff')))
                    {
                        string line;
                        int lineNumber=0;
                        while((line=reader.ReadLine())!=null)
                        {
                            if(++lineNumber%128==0)token.ThrowIfCancellationRequested();
                            if(line.Length>2048)continue;
                            var found=Setting.Match(line);
                            if(!found.Success)continue;
                            var name=found.Groups[1].Value;
                            if(!byName.ContainsKey(name) || !sources.Add(name))continue;
                            var item=byName[name];
                            if(Library.Ignore.Equals(item.cfg.Relative,rel))continue;
                            string position=Ui.English?"    line "+lineNumber:"    第 "+lineNumber+" 行";
                            string note=Path.GetFileName(rel)+position;
                            item.opt.OtherSources.Add(note);
                            scan.Findings.Add(new Finding{Level=1,Group=Ui.T("配置重复"),Title=item.opt.Key+Ui.T(" 在多个文件中设值"),SourcePath=path,
                                Body=Ui.T("编辑位置    ")+item.cfg.Relative+Ui.T("\n另见    ")+rel+position,
                                Suggest=Ui.T("同一变量可能受配置执行顺序影响。请核对相关文件。这里只提示重复设置，无法确定运行时的生效值。")});
                        }
                    }
                }
                catch(Exception ex) when(ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException || ex is ArgumentException)
                {scan.Warnings.Add(Ui.T("无法交叉核对配置  ")+Path.GetFileName(rel));}
            }
        }
        internal static ChangePlan Plan(ScanResult scan, CancellationToken token)
        {
            var p=new ChangePlan(scan.Root,Ui.T("更新玩法参数"));p.Bind(scan);
            Append(scan,p,scan.Configs.SelectMany(c=>c.Options.Where(o=>o.Changed).Select(o=>new {ID=c.File+"/"+o.Key,Value=o.Draft})).ToDictionary(o=>o.ID,o=>o.Value,Library.Ignore),token);
            Assert(p.Changes.Count>0,Ui.T("没有修改的参数。"));
            return p;
        }
        internal static Dictionary<string,string> Capture(ScanResult scan)
        {
            return scan.Configs.SelectMany(c=>c.Options.Select(o=>new {ID=c.File+"/"+o.Key,Value=o.Current})).ToDictionary(o=>o.ID,o=>o.Value,Library.Ignore);
        }
        // Parameter IDs are lookup keys only. File destinations always come from the current verified scan.
        internal static void Append(ScanResult scan,ChangePlan p,IDictionary<string,string> values,CancellationToken token)
        {
            var all=Capture(scan);
            int missed=values.Count(o=>!all.ContainsKey(o.Key));
            if(missed>0)p.Note(missed+Ui.T(" 个参数在当前安装中不可用，已跳过。"));
            if(!values.Any(o=>all.ContainsKey(o.Key) && all[o.Key]!=o.Value))return;
            p.Note(Ui.T("只替换下列数值，保留其余配置、注释、换行与原始编码。生效时间由插件决定，建议重启游戏后核对。"));
            foreach(var cfg in scan.Configs)
            {
                token.ThrowIfCancellationRequested();
                var changes=new Dictionary<string,string>(Library.Ignore);
                foreach(var option in cfg.Options)
                {
                    string candidate;
                    if(values.TryGetValue(cfg.File+"/"+option.Key,out candidate) && candidate!=option.Current)changes.Add(option.Key,candidate);
                }
                if(changes.Count==0)continue;
                string path=Target(scan.Root,cfg.Relative);
                byte[] original=Read(path,524288);
                Assert(Hash(original)==cfg.Stamp,Ui.T("配置已在外部修改，请重新扫描。"));
                var current=Parse(cfg.File,original);
                var content=new StringBuilder(current.body);
                var summary=new List<string>();
                foreach(var item in current.Options.OrderByDescending(o=>o.Offset))
                {
                    string next;
                    if(!changes.TryGetValue(item.Key,out next))continue;
                    string error=item.Problem(next);
                    Assert(error.Length==0,item.Key+"   "+error);
                    content.Remove(item.Offset,item.Current.Length).Insert(item.Offset,next);
                    var also=cfg.Options.First(o=>Library.Ignore.Equals(o.Key,item.Key)).OtherSources;
                    if(Library.Ignore.Equals(item.Key,"sm_voteban_time") && Option.Number(next)=="0")
                        p.Note(Ui.T("注意，投票封禁时长设为 0 会让投票通过后的封禁永久生效。"));
                    summary.Insert(0,item.Key+"     "+item.Current+"  →  "+next+(also.Count==0?"":Ui.T("\n    另有设置，可能覆盖该值    ")+string.Join(Ui.T("、"),also)));
                }
                Assert(summary.Count==changes.Count,Ui.T("部分参数无法核对，已停止。"));
                p.Note(cfg.Title+"    /    "+cfg.File+"\n"+string.Join("\n",summary));
                var after=current.Encode(content.ToString());
                var checkedFile=Parse(cfg.File,after);
                Assert(checkedFile.Options.Count==current.Options.Count && changes.All(c=>checkedFile.Options.Any(o=>o.Key==c.Key && o.Current==c.Value)),Ui.T("配置回读失败。"));
                p.Config(cfg.Relative,original,after);
            }
        }
    }
}
