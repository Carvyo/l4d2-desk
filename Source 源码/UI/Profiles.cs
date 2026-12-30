using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace L4D2Desk
{
    internal sealed class SceneRow:INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        internal Entry Target;
        internal bool Original, Added;
        internal bool Initial;
        bool wanted;
        public string Text=>Target.DisplayName;
        public bool Changed=>Target.SwitchState!=Wanted;
        public string Difference=>Changed?(Wanted?Ui.T("将启用"):Ui.T("将停用")):Added?Ui.T("新增 · 保留"):Original?Ui.T("已启用"):Ui.T("已停用");
        public bool Wanted
        {
            get=>wanted;
            set
            {
                if(wanted==value)return;wanted=value;
                foreach(var property in new[]{"Wanted","Difference","Changed"})PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(property));
            }
        }
    }

    internal sealed partial class Desktop
    {
        Preset scene;
        string originalName="";
        bool fillingScene,importingPreset;
        Dictionary<string,string> draftValues=new Dictionary<string,string>(Library.Ignore);
        bool WithParameters=>Get<CheckBox>("SceneOptions").IsChecked==true;
        internal Dictionary<string,string> ValuesToUse()=>WithParameters?new Dictionary<string,string>(draftValues,Library.Ignore):new Dictionary<string,string>(Library.Ignore);
        bool ValuesChanged=>WithParameters!=(scene!=null && scene.Values.Count>0) || WithParameters && scene!=null &&
            (draftValues.Count!=scene.Values.Count || draftValues.Any(x=>!scene.Values.ContainsKey(x.Key) || scene.Values[x.Key]!=x.Value));
        readonly List<SceneRow> drafts=new List<SceneRow>();
        bool SceneDirty=>data!=null && originalName!="" && (ValuesChanged || importingPreset || Field("SceneName").Text.Trim()!=originalName || drafts.Any(r=>r.Wanted!=r.Initial));
        void ConnectProfiles()
        {
            Fill("SceneScope",Ui.T("全部开关"),Ui.T("仅看差异"),Ui.T("工坊与本地"),Ui.T("插件"),Ui.T("地图战役"),Ui.T("已勾选"));
            Get<CheckBox>("SceneOptions").Click+=delegate {
                if(WithParameters && draftValues.Count==0)draftValues=ConfigFile.Capture(data);
                SceneStatus();
            };
            Button("Recapture").Click+=delegate {
                draftValues=ConfigFile.Capture(data);SceneStatus();
                Tell(Ui.T("已将文件中的当前参数填入预设草稿，未包含配置页尚未保存的编辑。"));
            };
            Button("ReadScene").Click+=delegate{
                if(!Ready || !DiscardScene())return;
                var dlg=new OpenFileDialog {Title=Ui.T("导入玩法预设"),Filter=Ui.T("L4D2 Desk 预设 (*.l4d2preset)|*.l4d2preset"),CheckFileExists=true,RestoreDirectory=true};
                if(dlg.ShowDialog(Window)==true)Attempt(()=>ImportPreset(dlg.FileName));
            };
            Button("WriteScene").Click+=delegate{Attempt(()=>{
                var item=new Preset(Field("SceneName").Text,DraftFlags(false),DateTime.Now,ValuesToUse());
                string path=PresetFile.Write(data.Root,item);
                Tell(Ui.T("已导出预设    ")+path);
                if(Confirm(Ui.T("已导出预设"),Ui.T("预设含名称、内容标识、所选开关与勾选的参数，不含实际游戏文件。\n\n")+path+Ui.T("\n\n在资源管理器中定位文件吗？")))Reveal(path,true);
            });};
            Button("NewScene").Click+=delegate {if(DiscardScene())LoadScene(null);};
            Button("RevertScene").Click+=delegate {if(DiscardScene())LoadScene(importingPreset?null:scene);};
            List("Scenes").SelectionChanged+=delegate{
                if(fillingScene || !Ready)return;
                var p=List("Scenes").SelectedItem as Preset;
                if(DiscardScene())LoadScene(p);
                else {fillingScene=true;List("Scenes").SelectedItem=importingPreset?null:scene;fillingScene=false;}
            };
            Button("SceneOn").Click+=delegate {SetShown(true);};
            Button("SceneOff").Click+=delegate {SetShown(false);};
            Button("DropScene").Click+=delegate {
                if(scene==null || !Ready || !Confirm(Ui.T("删除预设"),Ui.T("仅删除本机的「")+scene.Name+Ui.T("」和未保存的草稿。游戏中的文件和开关保持不变。继续吗？")))return;
                Attempt(()=>{data.Notes.Drop(data.Root,scene.Name);SetCounts();LoadScene(null);Tell(Ui.T("预设已删除，游戏开关保持不变。"));});
            };
            Field("SceneName").TextChanged+=delegate {if(!fillingScene)SceneStatus();};
            Field("SceneQuery").TextChanged+=delegate {if(!fillingScene)RefreshSceneRows();};
            Box("SceneScope").SelectionChanged+=delegate {if(!fillingScene)RefreshSceneRows();};
            List("SceneRows").AddHandler(ButtonBase.ClickEvent,new RoutedEventHandler((s,e)=>{
                var check=e.OriginalSource as CheckBox;
                var row=check?.DataContext as SceneRow;
                if(row!=null)
                {
                    row.Wanted=check.IsChecked==true;
                    SceneStatus();
                    if(Box("SceneScope").SelectedIndex==1 || Box("SceneScope").SelectedIndex==5)RefreshSceneRows();
                }
            }));
            Button("CloneScene").Click+=delegate {
                var name=NextSceneName(scene==null?Ui.T("我的玩法"):Library.Clean(scene.Name,30)+Ui.T(" 副本"));
                Field("SceneName").Text=name;Field("SceneName").SelectAll();Field("SceneName").Focus();
                Tell(Ui.T("输入新名称后点击保存预设。原预设会保留。"));
            };
            Button("SaveScene").Click+=delegate {Attempt(SaveScene);};
            Button("UseScene").Click+=delegate{
                if(!CanWrite)return;
                var flags=DraftFlags(false);var values=ValuesToUse();
                string name=Library.Clean(Field("SceneName").Text,42);
                if(SceneDirty && !Confirm(Ui.T("应用未保存的草稿"),Ui.T("这次会按当前勾选内容预览。应用后会重新扫描，未保存的预设草稿将丢弃。继续吗？")))return;
                var scan=data;
                Manage(null,false,false,ct=>BatchChanges.Build(scan,flags,Ui.T("应用玩法预设   /   ")+name,ct,values),scene:true);
            };
        }
        string NextSceneName(string basis)
        {
            var names=new HashSet<string>(data.Notes.Presets.Select(x=>x.Name),Library.Ignore);
            string name=basis;
            for(int i=2;names.Contains(name);i++)name=basis+" "+i;
            return name;
        }
        bool DiscardScene()=>!SceneDirty || Confirm(Ui.T("尚未保存预设"),Ui.T("切换后将丢弃当前草稿。继续吗？"));
        void ResetProfiles(bool changed)
        {
            var previous=scene?.Name;
            var saved=data.Notes.Presets;
            LoadScene(!changed && previous!=null?saved.FirstOrDefault(x=>x.Name==previous):saved.FirstOrDefault());
        }
        internal void ImportPreset(string path)
        {
            var incoming=PresetFile.Open(path);
            LoadScene(incoming,true);
            Field("SceneName").Text=NextSceneName(Library.Clean(incoming.Name,36));
            Tell(Ui.T("已读入预设草稿。先核对差异，再保存或应用。没有下载文件或修改游戏。"));
        }
        internal void LoadScene(Preset next,bool importing=false)
        {
            fillingScene=true;
            scene=next;importingPreset=importing;
            draftValues=next!=null?new Dictionary<string,string>(next.Values,Library.Ignore):new Dictionary<string,string>(Library.Ignore);
            Get<CheckBox>("SceneOptions").IsChecked=draftValues.Count>0;
            var list=List("Scenes");
            list.ItemsSource=data.Notes.Presets.ToArray();list.SelectedItem=importing?null:scene;
            if(scene!=null && !importing)list.ScrollIntoView(scene);
            originalName=scene?.Name ?? NextSceneName(Ui.T("我的玩法"));
            Field("SceneName").Text=originalName;
            Field("SceneQuery").Clear();Box("SceneScope").SelectedIndex=0;
            drafts.Clear();
            foreach(var e in data.Switches.Values.OrderBy(x=>x.AddonKey==""?1:0).ThenBy(x=>x.DisplayName))
            {
                bool saved=false;
                bool recorded=scene!=null && scene.Flags.TryGetValue(e.SwitchKey,out saved);
                bool flag=recorded?saved:e.SwitchState.Value;
                drafts.Add(new SceneRow{Target=e,Original=e.SwitchState.Value,Initial=flag,Wanted=flag,Added=scene!=null && !recorded});
            }
            fillingScene=false;
            RefreshSceneRows();
        }
        void SetShown(bool value)
        {
            foreach(var row in List("SceneRows").Items.Cast<SceneRow>().ToList())row.Wanted=value;
            RefreshSceneRows();
        }
        internal Dictionary<string,bool> DraftFlags(bool saving)
        {
            var flags=scene==null?new Dictionary<string,bool>(Library.Ignore):new Dictionary<string,bool>(scene.Flags,Library.Ignore);
            foreach(var row in drafts)
                if(saving || !row.Added || row.Changed)flags[row.Target.SwitchKey]=row.Wanted;
            return flags;
        }
        void SaveScene()
        {
            if(!Ready)return;
            string name=Library.Clean(Field("SceneName").Text,42);
            bool exists=data.Notes.Presets.Any(x=>Library.Ignore.Equals(x.Name,name));
            if(exists && !Confirm(Ui.T("更新同名预设"),Ui.T("将用当前的全部开关替换「")+name+Ui.T("」，包括后来新增的项目。此操作只更新本机预设。继续吗？")))return;
            data.Notes.SavePreset(data.Root,name,DraftFlags(true),exists,ValuesToUse());
            SetCounts();LoadScene(data.Notes.Presets.Single(x=>Library.Ignore.Equals(name,x.Name)));
            Tell(Ui.T("已保存预设「")+name+Ui.T("」。游戏开关保持不变。"));
        }
        void RefreshSceneRows()
        {
            if(data==null)return;
            string key=Field("SceneQuery").Text.Trim();
            int mode=Box("SceneScope").SelectedIndex;
            var rows=drafts.Where(row=>key.Length==0 || row.Target.Search(new[]{key})).Where(row=>
                mode==0 || mode==1 && row.Changed || mode==2 && row.Target.AddonKey!="" ||
                mode==3 && row.Target.AddonKey=="" || mode==4 && row.Target.Map || mode==5 && row.Wanted).ToArray();
            List("SceneRows").ItemsSource=rows;
            Text("SceneEmpty").Visibility=Show(rows.Length==0);
            Button("SceneOn").IsEnabled=Button("SceneOff").IsEnabled=rows.Length>0;
            SceneStatus();
        }
        private void SceneStatus()
        {
            if(data==null)return;
            int missing=scene?.Flags.Keys.Count(x=>!data.Switches.ContainsKey(x))??0;
            int count=drafts.Count(x=>x.Changed);
            var current=ConfigFile.Capture(data);
            int delta=WithParameters?draftValues.Count(x=>current.ContainsKey(x.Key) && current[x.Key]!=x.Value):0;
            int absent=WithParameters?draftValues.Count(x=>!current.ContainsKey(x.Key)):0;
            Get<CheckBox>("SceneOptions").IsEnabled=current.Count!=0 || draftValues.Count!=0;
            Text("SceneOptionSummary").Text=WithParameters?draftValues.Count+Ui.T(" 个参数  ·  ")+delta+Ui.T(" 项变化")+(absent==0?"":Ui.T("  ·  跳过 ")+absent+Ui.T(" 项")):Ui.T("只保存开关");
            Button("Recapture").Visibility=Show(WithParameters && current.Count!=0);
            Text("SceneDescription").Text=(importingPreset?Ui.T("导入草稿。"):"")+Ui.T("勾选为启用。全开和全关只影响筛选结果。保存预设不改游戏文件。")+
                (missing==0?"":"    "+missing+Ui.T(" 项暂不可用，应用时跳过。"))+(drafts.Any(x=>x.Added)?Ui.T("   后装项目默认保持不变。"):"");
            Text("SceneStats").Text=(SceneDirty?Ui.T("草稿  ·  "):"")+drafts.Count+Ui.T(" 组开关    /    已选 ")+drafts.Count(x=>x.Wanted)+"    /    "+(count+delta)+Ui.T(" 项变化");
            Button("UseScene").IsEnabled=CanWrite && (count+delta)>0;
            Button("WriteScene").IsEnabled=Ready && !string.IsNullOrWhiteSpace(Field("SceneName").Text) && (drafts.Count!=0 || WithParameters);
            Button("SaveScene").IsEnabled=Ready && !data.Notes.ReadOnly && !string.IsNullOrWhiteSpace(Field("SceneName").Text) && (drafts.Count>0 || WithParameters);
            Button("CloneScene").IsEnabled=scene!=null && !data.Notes.ReadOnly;
            Button("DropScene").IsEnabled=scene!=null && !importingPreset && !data.Notes.ReadOnly;
            Button("RevertScene").IsEnabled=SceneDirty;
        }
    }
}
