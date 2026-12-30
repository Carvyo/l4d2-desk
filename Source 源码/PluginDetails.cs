using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace L4D2Desk
{
    internal static class PluginDetails
    {
        // Hints for the individual modules shipped with the local platform. These are
        // displayed only when a payload matches an actual package at the same path.
        static readonly Dictionary<string, string> Modules = new Dictionary<string, string>(Library.Ignore)
        {
            {"admin-flatfile", Ui.T("从本地管理员配置读取用户组、权限和权限覆盖规则。")},
            {"adminhelp", Ui.T("向管理员列出可用命令和帮助信息。")},
            {"adminmenu", Ui.T("提供 SourceMod 管理菜单，其他插件可在这里添加菜单项。")},
            {"antiflood", Ui.T("限制短时间内重复发送的聊天消息。")},
            {"basebans", Ui.T("提供基础封禁管理命令。")},
            {"basechat", Ui.T("提供管理员聊天、通知与公告功能。")},
            {"basecomm", Ui.T("管理玩家的文字聊天和语音发言权限。")},
            {"basecommands", Ui.T("提供服务器管理、玩家管理等基础命令。")},
            {"basetriggers", Ui.T("提供当前地图、剩余时间等常用信息查询。")},
            {"basevotes", Ui.T("提供基础的管理员投票功能。")},
            {"clientprefs", Ui.T("供其他插件保存和读取玩家偏好设置。")},
            {"funcommands", Ui.T("提供可由管理员调用的娱乐效果。")},
            {"funvotes", Ui.T("提供娱乐玩法的投票命令。")},
            {"playercommands", Ui.T("提供对指定玩家执行管理操作的命令。")},
            {"reservedslots", Ui.T("为具有相应权限的玩家保留服务器席位。")},
            {"sounds", Ui.T("提供由管理员触发的游戏内声音播放功能。")},
            {"admin-sql-prefetch", Ui.T("预先从 SQL 数据库载入管理员权限信息。")},
            {"admin-sql-threaded", Ui.T("异步从 SQL 数据库查询管理员权限信息。")},
            {"mapchooser", Ui.T("通过投票选择下一张地图。")},
            {"nominations", Ui.T("允许玩家为下一轮地图投票提名候选地图。")},
            {"randomcycle", Ui.T("随机选择服务器的下一张地图。")},
            {"rockthevote", Ui.T("汇总玩家的换图请求，满足条件后发起换图投票。")},
            {"sql-admin-manager", Ui.T("提供管理 SQL 管理员记录的命令。")},
            {"LMCCore", Ui.T("为关联插件提供角色模型与外观管理的基础功能。")},
            {"LMC_Black_and_White_Notifier", Ui.T("用外观提示队友已处于黑白状态。")},
            {"sourcescramble_manager", Ui.T("管理 Source Scramble 扩展使用的配置，供依赖它的功能包使用。")},
            {"l4d2_M60_nodrop_ammopile_patch", Ui.T("负责组合包中的 M60 游戏内补给规则。")},
            {"l4d2_GrenadeLauncher_AmmoPile_patch", Ui.T("负责组合包中的榴弹发射器游戏内补给规则。")}
        };

        internal static void Describe(ScanResult result)
        {
            foreach (Entry file in result.PluginFiles)
            {
                List<Entry> owners;
                if (!result.Matches.TryGetValue(file.Id, out owners) || owners.Count == 0) continue;
                file.Source = "JSGME";
                file.Original = string.Join("\r\n", owners.Select(x => x.Id));
                file.Attention = owners.Count != 1 || owners.Any(x => x.Attention || !x.Deployed);
                file.Tags += " " + string.Join(" ", owners.Select(x => x.Title));
                file.Evidence = Ui.T("此文件与以下旧包中的同路径文件 SHA-256 一致：\n") +
                    string.Join("\n", owners.Select(x => x.Title + Ui.T("  ·  整包") + x.State)) +
                    Ui.T("\n目录位置不代表插件已在游戏中加载。");
                if (owners.Count > 1)
                {
                    file.Description = Ui.T("多个旧包包含同一份文件，无法确定是由哪一个包安装的。");
                    continue;
                }
                var owner = owners[0];
                string summary;
                if (Modules.TryGetValue(Path.GetFileNameWithoutExtension(file.Title), out summary))
                {
                    file.Description = summary;
                    file.Origin = Ui.T("按模块名称与旧包归属整理，非运行检测。");
                }
                else
                {
                    file.Description = owner.Description;
                    file.Origin = Ui.T("这是所属功能包的用途，不是单独加载测试结果。");
                }
                if (owner.Category != "平台") file.Tags += " " + owner.Tags;
            }
        }
    }
}
