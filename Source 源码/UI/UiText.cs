using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Markup;
using System.Xml;

namespace L4D2Desk
{
    // One language per process. Workers, view models and in-flight previews never
    // see a mixture of two locales. Only call T with built-in text or label keys.
    internal static class Ui
    {
        internal static readonly bool English = Preferences.StartInEnglish();
        static readonly Dictionary<string,string> labels = English ? ReadLabels() : null;

        internal static void SetCulture()
        {
            var culture = CultureInfo.GetCultureInfo(English ? "en-US" : "zh-CN");
            CultureInfo.DefaultThreadCurrentUICulture = culture;
            Thread.CurrentThread.CurrentUICulture = culture;
        }

        static Stream Resource(string name) => typeof(Ui).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidDataException("Missing resource: " + name);

        // A literal backslash is escaped first. \s keeps leading/trailing spaces
        // visible in the table. A malformed built-in table is a packaging error.
        static string Decode(string value)
        {
            if (value.IndexOf('\\') < 0) return value;
            var text = new StringBuilder(value.Length);
            for (int i=0;i<value.Length;i++)
            {
                if (value[i]!='\\') { text.Append(value[i]); continue; }
                if (++i==value.Length) throw new InvalidDataException("Bad English.tsv escape");
                switch (value[i])
                {
                    case 'n': text.Append('\n'); break;
                    case 'r': text.Append('\r'); break;
                    case 's': text.Append(' '); break;
                    case 't': text.Append('\t'); break;
                    case '\\': text.Append('\\'); break;
                    default: throw new InvalidDataException("Bad English.tsv escape");
                }
            }
            return text.ToString();
        }

        static Dictionary<string,string> ReadLabels()
        {
            var result = new Dictionary<string,string>(StringComparer.Ordinal);
            using (var reader = new StreamReader(Resource("English.tsv"),new UTF8Encoding(false,true)))
            {
                string line;
                while ((line=reader.ReadLine())!=null)
                {
                    if (line.Length==0 || line.StartsWith("#",StringComparison.Ordinal)) continue;
                    var fields=line.Split('\t');
                    if (fields.Length!=2 || fields[0]=="" || fields[1]=="")
                        throw new InvalidDataException("Invalid English.tsv row");
                    result.Add(Decode(fields[0]),Decode(fields[1]));
                }
            }
            return result;
        }

        internal static string T(string key)
        {
            if (!English || string.IsNullOrEmpty(key)) return key;
            string value;
            return labels.TryGetValue(key,out value) ? value : key;
        }

        internal static string Chapters(int n) => English && n==1?"1 chapter":n+T(" 关");
        internal static string Gap => English?" ":"";

        internal static Window LoadShell()
        {
            using (var shell = Resource("Shell.xaml"))
            {
                if (!English) return (Window)XamlReader.Load(shell);
                // Resolve static text before WPF creates any templates. Leave
                // bindings, commands, control names and user content untouched.
                var doc = new XmlDocument { XmlResolver=null };
                using (var input = XmlReader.Create(shell,new XmlReaderSettings { DtdProcessing=DtdProcessing.Prohibit, XmlResolver=null }))
                    doc.Load(input);
                doc.DocumentElement.SetAttribute("Language","en-US");
                foreach (XmlElement item in doc.GetElementsByTagName("*"))
                    foreach (XmlAttribute attr in item.Attributes)
                        switch (attr.Name)
                        {
                            case "Title": case "Text": case "ToolTip": case "Content":
                            case "AutomationProperties.Name": case "Value":
                                if (attr.Value.Length>0 && attr.Value[0]!='{') attr.Value=T(attr.Value);
                                break;
                        }
                using (var input = new XmlNodeReader(doc)) return (Window)XamlReader.Load(input);
            }
        }
    }

    internal sealed partial class Desktop
    {
        bool reopen;
        void ConnectLanguage()
        {
            var button = Button("SwitchLanguage");
            button.ToolTip = Ui.English ? "Switch to Simplified Chinese" : "切换到英文";
            System.Windows.Automation.AutomationProperties.SetName(button,(string)button.ToolTip);
            button.Click += delegate
            {
                if (work!=null || managing || writing || renderWorker || renderRecover || renderProbe || sampler!=null)
                {
                    Tell(Ui.English ? "Finish the current operation or render session before switching languages." :
                        "请等当前操作或渲染会话结束后再切换语言。");
                    return;
                }
                if (!Confirm(Ui.English ? "Switch to Chinese" : "切换到 English",
                    Ui.English ? "Reopen the manager in Simplified Chinese? Game files and Steam settings will stay unchanged." :
                    "现在以英文重新打开管理器吗？游戏文件和 Steam 设置保持不变。")) return;
                reopen=true;
                Window.Close();
                if (!closed) reopen=false;
            };
            // Registered after the existing write, render and unsaved-edit guards.
            Window.Closing += (sender,args) =>
            {
                if (!reopen || args.Cancel) return;
                try
                {
                    if (!string.IsNullOrEmpty(detected)) Journal.Store(detected);
                    Preferences.SaveLanguage(!Ui.English);
                }
                catch (Exception ex)
                {
                    args.Cancel=true;
                    MessageBox.Show(Window,(Ui.English ? "Could not save language. " : "语言选择未保存。")+ex.Message,
                        "L4D2 Desk",MessageBoxButton.OK,MessageBoxImage.Warning);
                }
            };
        }
    }
}
