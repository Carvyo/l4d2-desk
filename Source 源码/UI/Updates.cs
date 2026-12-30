using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace L4D2Desk
{
    internal sealed class DeskRelease
    {
        const string Repository="Carvyo/l4d2-desk";
        const string Api="https://api.github.com/repos/"+Repository+"/releases/latest";
        const string Releases="https://github.com/"+Repository+"/releases/";
        internal const string LatestPage=Releases+"latest";
        const int JsonLimit=1024*1024, ZipLimit=128*1024*1024;
        internal static readonly Version Current=new Version(typeof(DeskRelease).Assembly.GetName().Version.ToString(3));
        internal Version Version { get; private set; }
        internal string Notes { get; private set; }
        internal string Page { get; private set; }
        internal string FileName { get; private set; }
        internal string Sha256 { get; private set; }
        internal long Size { get; private set; }
        string download;
        internal bool CanDownload => download!=null;
        internal bool IsNewer => Version>Current;

        [DataContract]
        sealed class Release
        {
            [DataMember(IsRequired=true)] public string tag_name { get; set; }
            [DataMember(IsRequired=true)] public bool draft { get; set; }
            [DataMember(IsRequired=true)] public bool prerelease { get; set; }
            [DataMember] public string body { get; set; }
            [DataMember] public Asset[] assets { get; set; }
        }
        [DataContract]
        sealed class Asset
        {
            [DataMember] public string name { get; set; }
            [DataMember] public string state { get; set; }
            [DataMember] public long size { get; set; }
            [DataMember] public string digest { get; set; }
            [DataMember] public string browser_download_url { get; set; }
        }

        // Accept only the exact portable package for this language. Never follow
        // a link embedded in the release notes or trust a supplied page URL.
        internal static DeskRelease Parse(string json,bool english)
        {
            if(string.IsNullOrEmpty(json) || Encoding.UTF8.GetByteCount(json)>JsonLimit)throw new InvalidDataException();
            Release release;
            try
            {
                using(var stream=new MemoryStream(Encoding.UTF8.GetBytes(json)))
                    release=(Release)new DataContractJsonSerializer(typeof(Release)).ReadObject(stream);
            }
            catch(SerializationException ex){throw new InvalidDataException("Invalid GitHub release.",ex);}
            if(release==null || release.draft || release.prerelease ||
                !Regex.IsMatch(release.tag_name??"",@"\Av?[0-9]{1,9}\.[0-9]{1,9}\.[0-9]{1,9}\z"))
                throw new InvalidDataException();
            var tag=release.tag_name;
            var number=tag.TrimStart('v');
            var version=new Version(number);
            if(version.ToString()!=number)throw new InvalidDataException();
            var name="L4D2Desk-"+number+"-win-x64"+(english?"-en":"")+".zip";
            var url=Releases+"download/"+tag+"/"+name;
            string notes=Regex.Replace(release.body??"", @"[\x00-\x08\x0b\x0c\x0e-\x1f\u202a-\u202e\u2066-\u2069]","").Trim();
            var result=new DeskRelease {
                Version=version,Page=Releases+"tag/"+tag,FileName=name,
                Notes=notes.Length>8192?notes.Substring(0,8192)+"…":notes
            };
            Asset package=null;
            foreach(var asset in release.assets??Array.Empty<Asset>())
                if(asset?.name==name)
                {
                    if(package!=null)return result;
                    package=asset;
                }
            if(package!=null && package.state=="uploaded" && package.browser_download_url==url &&
                package.size>0 && package.size<=ZipLimit && Regex.IsMatch(package.digest??"",@"\Asha256:[a-fA-F0-9]{64}\z"))
            {
                result.Size=package.size;
                result.Sha256=package.digest.Substring(7);
                result.download=url;
            }
            return result;
        }

        static readonly Lazy<HttpClient> Client=new Lazy<HttpClient>(CreateClient);
        static HttpClient CreateClient()
        {
            var handler=new HttpClientHandler {AllowAutoRedirect=false,UseCookies=false,UseDefaultCredentials=false};
            var client=new HttpClient(handler){MaxResponseContentBufferSize=JsonLimit,Timeout=Timeout.InfiniteTimeSpan};
            client.DefaultRequestHeaders.UserAgent.ParseAdd("L4D2Desk");
            return client;
        }
        internal static async Task<DeskRelease> CheckAsync(bool english,CancellationToken token)
        {
            using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(token))
            using(var request=new HttpRequestMessage(HttpMethod.Get,Api))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(12));
                request.Headers.Accept.ParseAdd("application/vnd.github+json");
                request.Headers.Add("X-GitHub-Api-Version","2026-03-10");
                using(var response=await Client.Value.SendAsync(request,timeout.Token).ConfigureAwait(false))
                {
                    if(response.StatusCode!=HttpStatusCode.OK)throw new HttpRequestException();
                    return Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false),english);
                }
            }
        }

        // GitHub signs the query string. Keep it in memory and accept only a
        // single hop to the release storage path for this repository's numeric ID.
        internal static bool AllowedRedirect(Uri target)
        {
            const string prefix="https://release-assets.githubusercontent.com/github-production-release-asset/1517341774/";
            if(target==null || !target.IsAbsoluteUri || !target.OriginalString.StartsWith(prefix,StringComparison.Ordinal) ||
                target.Host!="release-assets.githubusercontent.com" || target.Fragment!="")return false;
            string path=target.OriginalString.Split('?')[0];
            return path.Length==prefix.Length+36 && Guid.TryParseExact(path.Substring(prefix.Length),"D",out _);
        }
        internal static void CheckDestination(string destination)
        {
            if(!Regex.IsMatch(destination??"",@"\A[a-zA-Z]:\\") || destination.IndexOf(':',2)>=0 ||
                Path.GetFullPath(destination)!=destination || !destination.EndsWith(".zip",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException();
            SafeFiles.Leaf(Path.GetFileName(destination));
            SafeFiles.Dir(Path.GetDirectoryName(destination));
            if(SafeFiles.Exists(destination))throw new IOException();
        }
        internal async Task DownloadAsync(string destination,IProgress<int> progress,CancellationToken token)
        {
            if(!CanDownload)throw new InvalidOperationException();
            CheckDestination(destination);
            using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                timeout.CancelAfter(TimeSpan.FromMinutes(5));
                var url=new Uri(download);
                for(int hop=0;hop<=1;hop++)
                using(var response=await Client.Value.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,timeout.Token).ConfigureAwait(false))
                {
                    if(hop==0 && (response.StatusCode==HttpStatusCode.Found || response.StatusCode==HttpStatusCode.TemporaryRedirect)
                        && AllowedRedirect(response.Headers.Location))
                    {
                        url=response.Headers.Location;
                        continue;
                    }
                    long? length=response.Content?.Headers.ContentLength;
                    if(response.StatusCode!=HttpStatusCode.OK || (length.HasValue && length.Value!=Size))
                        throw new InvalidDataException();
                    using(timeout.Token.Register(response.Dispose))
                    using(var source=await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        await SaveVerifiedAsync(source,destination,progress,timeout.Token).ConfigureAwait(false);
                    return;
                }
            }
        }

        // Keep an incomplete or mismatched ZIP out of the final location, even
        // if the destination is created by another process during this transfer.
        internal async Task SaveVerifiedAsync(Stream source,string destination,IProgress<int> progress,CancellationToken token)
        {
            if(!CanDownload)throw new InvalidOperationException();
            CheckDestination(destination);
            string folder=Path.GetDirectoryName(destination);
            string temp=Path.Combine(folder,Guid.NewGuid().ToString("N")+".part");
            bool created=false;
            try
            {
                token.ThrowIfCancellationRequested();
                using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true))
                {
                    created=true;
                    var buffer=new byte[65536];
                    long total=0;
                    int read,percent=0;
                    while((read=await source.ReadAsync(buffer,0,buffer.Length,token).ConfigureAwait(false))>0)
                    {
                        total+=read;
                        if(total>Size)throw new InvalidDataException();
                        await output.WriteAsync(buffer,0,read,token).ConfigureAwait(false);
                        int next=(int)(total*100/Size);
                        if(next!=percent)progress?.Report(percent=next);
                    }
                    if(total!=Size)throw new InvalidDataException();
                    output.Flush(true);
                }
                if(!string.Equals(SafeFiles.Hash(temp),Sha256,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException();
                token.ThrowIfCancellationRequested();
                File.Move(temp,destination);
                created=false;
            }
            finally { if(created && SafeFiles.Exists(temp))File.Delete(temp); }
        }
    }

    // Portable state contains just the setting, the last attempt in UTC and
    // the last confirmed version. A failed lookup never clears an existing badge.
    internal sealed class UpdateSettings
    {
        static string Folder=>Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"L4D2Desk-Data");
        static string FilePath=>Path.Combine(Folder,"updates.txt");
        string expected="-";
        internal bool Enabled {get;private set;}=true;
        internal DateTime Attempt {get;private set;}
        internal Version Latest {get;private set;}

        internal static UpdateSettings Load()
        {
            try
            {
                if(!SafeFiles.Exists(Folder))return new UpdateSettings();
                SafeFiles.Dir(Folder);
                if(!SafeFiles.Exists(FilePath))return new UpdateSettings();
                byte[] bytes=SafeFiles.Read(FilePath,128);
                var parts=Encoding.UTF8.GetString(bytes).Trim().Split('|');
                if(parts.Length!=3 || (parts[0]!="on" && parts[0]!="off"))throw new InvalidDataException();
                var latest=parts[2]=="-"?null:new Version(parts[2]);
                if(latest!=null && (latest.Build<0 || latest.Revision>=0))throw new InvalidDataException();
                return new UpdateSettings {
                    expected=SafeFiles.Hash(bytes),Enabled=parts[0]=="on",Latest=latest,
                    Attempt=new DateTime(long.Parse(parts[1],CultureInfo.InvariantCulture),DateTimeKind.Utc)
                };
            }
            catch(Exception){return new UpdateSettings {Enabled=false,expected=null};}
        }
        internal bool Save(bool enabled,DateTime attempt,Version latest)
        {
            if(expected==null)return false;
            try
            {
                SafeFiles.Dir(AppDomain.CurrentDomain.BaseDirectory);
                Directory.CreateDirectory(Folder);
                SafeFiles.Dir(Folder);
                byte[] bytes=Encoding.UTF8.GetBytes((enabled?"on":"off")+"|"+
                    attempt.Ticks.ToString(CultureInfo.InvariantCulture)+"|"+(latest?.ToString()??"-")+"\n");
                Preferences.WritePreference(FilePath,expected,bytes);
                expected=SafeFiles.Hash(bytes);
                Enabled=enabled;Attempt=attempt;Latest=latest;
                return true;
            }
            catch(Exception){return false;}
        }
        internal bool BeginDailyCheck(DateTime now)
        {
            // Persist before connecting so repeated offline launches stay quiet.
            if(!Enabled || (now>=Attempt && now-Attempt<TimeSpan.FromDays(1)))return false;
            if(Save(true,now,Latest))return true;
            Enabled=false;
            return false;
        }
    }

    internal sealed partial class Desktop
    {
        UpdateSettings updateSettings;
        CancellationTokenSource updateLifetime;
        Task<DeskRelease> updateRequest;

        void ConnectUpdates()
        {
            var button=Button("UpdateCheck");
            Text("Version").Text="v"+DeskRelease.Current;
            ShowUpdateBadge(null);
            // Test shells are created without preferences or hosted by a separate
            // smoke-test executable. Neither path should read state or go online.
            if(preferences==null || System.Reflection.Assembly.GetEntryAssembly()!=typeof(Desktop).Assembly)
            {
                button.IsEnabled=false;
                return;
            }
            updateLifetime=new CancellationTokenSource();
            Window.Closed+=delegate {updateLifetime.Cancel();updateLifetime.Dispose();};
            button.IsEnabled=false;
            Window.Loaded+=async delegate {
                if(updateSettings!=null || closed)return;
                bool due=false;
                updateSettings=await Task.Run(()=>{
                    var state=UpdateSettings.Load();
                    due=state.BeginDailyCheck(DateTime.UtcNow);
                    return state;
                });
                if(closed)return;
                ShowUpdateBadge(updateSettings.Latest);
                button.IsEnabled=true;
                if(due)await CheckForUpdates();
            };
            button.Click+=delegate { if(updateSettings!=null && !writing)Attempt(()=>UpdateDialog().ShowDialog()); };
        }
        void ShowUpdateBadge(Version version)
        {
            bool newer=version!=null && version>DeskRelease.Current;
            Get<FrameworkElement>("UpdateDot").Visibility=Show(newer);
            var button=Button("UpdateCheck");
            button.ToolTip=newer?(Ui.English?"Update available · v":"发现新版本 · v")+version:
                (Ui.English?"Check for updates on GitHub":"检查 GitHub 更新");
            System.Windows.Automation.AutomationProperties.SetName(button,(string)button.ToolTip);
        }
        Task<DeskRelease> CheckForUpdates()
        {
            if(updateRequest==null || updateRequest.IsCompleted)updateRequest=RefreshRelease();
            return updateRequest;
        }
        async Task<DeskRelease> RefreshRelease()
        {
            try
            {
                var token=updateLifetime.Token;
                var release=await Task.Run(()=>DeskRelease.CheckAsync(Ui.English,token),token);
                if(closed)return null;
                ShowUpdateBadge(release.Version);
                updateSettings.Save(updateSettings.Enabled,DateTime.UtcNow,release.Version);
                return release;
            }
            catch(Exception){return null;}
        }

        internal Window UpdateDialog()
        {
            bool en=Ui.English;
            var dialog=new Window {
                Title=en?"L4D2 Desk  ·  Updates":"L4D2 Desk  ·  检查更新",Owner=Window,
                WindowStartupLocation=WindowStartupLocation.CenterOwner,
                Width=576,Height=454,MinWidth=528,MinHeight=368
            };
            DialogStyle(dialog);
            var panel=new DockPanel {Margin=new Thickness(24,20,24,20)};
            var top=new StackPanel {Margin=new Thickness(0,0,0,16)};
            var headline=new TextBlock {FontSize=20,FontWeight=FontWeights.SemiBold};
            var versions=new TextBlock {Style=(Style)Window.Resources["Subtle"],Margin=new Thickness(0,6,0,0)};
            top.Children.Add(headline);top.Children.Add(versions);
            DockPanel.SetDock(top,Dock.Top);panel.Children.Add(top);
            var bottom=new StackPanel {Margin=new Thickness(0,12,0,0)};
            var status=new TextBlock {Foreground=(Brush)Window.Resources["Sub"],FontSize=13,TextWrapping=TextWrapping.Wrap};
            var automatic=new CheckBox {
                Content=en?"Check GitHub at startup, at most once every 24 hours":"启动时自动检查 GitHub 更新，每 24 小时最多一次",
                Margin=new Thickness(0,13,0,17),IsChecked=updateSettings.Enabled
            };
            bottom.Children.Add(status);bottom.Children.Add(automatic);
            var actions=new DockPanel();
            var github=new Button {Content=en?"View on GitHub":"前往 GitHub"};
            var close=new Button {Content=en?"Close":"关闭",IsCancel=true,MinWidth=72};
            var check=new Button {Content=en?"Check again":"重新检查",Margin=new Thickness(8,0,8,0)};
            var download=new Button {Content=en?"Download ZIP":"下载便携包",Style=(Style)Window.Resources["Primary"],Margin=new Thickness(0,0,8,0)};
            DockPanel.SetDock(github,Dock.Left);actions.Children.Add(github);
            DockPanel.SetDock(close,Dock.Right);actions.Children.Add(close);
            DockPanel.SetDock(download,Dock.Right);actions.Children.Add(download);
            check.HorizontalAlignment=HorizontalAlignment.Right;actions.Children.Add(check);
            bottom.Children.Add(actions);
            DockPanel.SetDock(bottom,Dock.Bottom);panel.Children.Add(bottom);
            var notes=new TextBox {Style=(Style)Window.Resources["Copyable"],VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
            TextBlock.SetLineHeight(notes,22);
            panel.Children.Add(new Border {Padding=new Thickness(14,11,12,11),CornerRadius=new CornerRadius(8),
                Background=(Brush)Window.Resources["Base"],Child=notes});
            dialog.Content=panel;

            DeskRelease release=null;
            string current=(en?"Installed  v":"当前版本  v")+DeskRelease.Current;
            async Task Refresh()
            {
                check.IsEnabled=false;
                download.Visibility=Visibility.Collapsed;
                headline.Text=en?"Checking GitHub…":"正在检查 GitHub 更新…";
                versions.Text=current;
                notes.Text=en?"Looking for the latest stable release.":"正在获取最新正式版的发布说明。";
                status.Text=en?"Updates are never installed automatically.":"程序不会自动安装或替换文件。";
                release=await CheckForUpdates();
                if(!dialog.IsLoaded)return;
                check.IsEnabled=true;
                if(release==null)
                {
                    headline.Text=en?"Couldn’t check for updates":"暂时无法检查更新";
                    if(updateSettings.Latest!=null)
                        versions.Text+=(en?"      Last seen  v":"      上次查到  v")+updateSettings.Latest;
                    notes.Text=en?"Check your connection and try again, or open the GitHub release page.":
                        "请检查网络后重试，也可以直接前往 GitHub 查看最新发布。";
                    return;
                }
                headline.Text=release.IsNewer?(en?"Update available":"发现新版本"):
                    release.Version==DeskRelease.Current?(en?"You’re up to date":"已是最新版本"):
                    (en?"Your version is ahead of GitHub":"当前版本高于 GitHub 正式版");
                versions.Text=current+(en?"      Latest release  v":"      最新正式版  v")+release.Version;
                notes.Text=release.Notes==""?(en?"No release notes provided.":"本次发布未提供说明。"):release.Notes;
                notes.ScrollToHome();
                if(release.IsNewer)
                {
                    download.Visibility=Show(release.CanDownload);
                    status.Text=release.CanDownload?
                        release.FileName+"  ·  "+DeskIndex.Size(release.Size)+(en?"  ·  SHA-256 checked on save":"  ·  保存时校验 SHA-256"):
                        (en?"No verifiable English ZIP is available. See the release on GitHub.":"暂无可校验的中文便携包，请前往 GitHub 查看。");
                }
            }
            dialog.Loaded+=async delegate {await Refresh();};
            check.Click+=async delegate {await Refresh();};
            automatic.Click+=delegate {
                if(updateSettings.Save(automatic.IsChecked==true,updateSettings.Attempt,updateSettings.Latest))return;
                automatic.IsChecked=updateSettings.Enabled;
                MessageBox.Show(dialog,en?"Couldn’t save the setting. Check the portable folder permissions.":
                    "设置未保存，请检查便携目录是否可写或设置文件是否被其他程序修改。",dialog.Title,MessageBoxButton.OK,MessageBoxImage.Warning);
            };
            github.Click+=delegate {
                try {Process.Start(new ProcessStartInfo(release?.Page??DeskRelease.LatestPage){UseShellExecute=true});}
                catch(Exception){status.Text=en?"Couldn’t open the GitHub page.":"无法打开 GitHub 发布页。";}
            };
            CancellationTokenSource transfer=null;
            dialog.Closing+=(sender,e)=>{
                if(transfer==null)return;
                e.Cancel=true;
                transfer.Cancel();
            };
            download.Click+=async delegate {
                try
                {
                    var save=new SaveFileDialog {FileName=release.FileName,Filter="ZIP (*.zip)|*.zip",
                        Title=en?"Save to a new ZIP file":"另存为新的 ZIP 文件",DefaultExt=".zip",OverwritePrompt=false};
                    if(save.ShowDialog(dialog)!=true)return;
                    string path=save.FileName;
                    check.IsEnabled=download.IsEnabled=false;
                    close.Content=en?"Cancel":"取消下载";
                    transfer=CancellationTokenSource.CreateLinkedTokenSource(updateLifetime.Token);
                    status.Text=en?"Downloading…":"正在下载…";
                    var progress=new Progress<int>(n=>{
                        if(transfer!=null)status.Text=n==100?(en?"Verifying SHA-256…":"正在校验 SHA-256…"):
                            (en?"Downloading  ":"正在下载  ")+n+"%";
                    });
                    await Task.Run(()=>release.DownloadAsync(path,progress,transfer.Token));
                    status.Text=en?"SHA-256 verified. Extract the ZIP to a new folder to use this version.":
                        "SHA-256 校验通过。将便携包解压到新目录即可使用。";
                    notes.Text=path+"\r\n\r\nSHA-256  "+release.Sha256+"\r\n\r\n"+release.Notes;
                    notes.ScrollToHome();
                }
                catch(Exception)
                {
                    status.Text=transfer?.IsCancellationRequested==true?(en?"Download cancelled.":"下载已取消。"):
                        (en?"Couldn’t save or verify the ZIP. Pick a new file on a local disk or visit GitHub.":
                        "无法保存或校验便携包。请在本机磁盘上选择新的 .zip 文件，或前往 GitHub。");
                }
                finally
                {
                    transfer?.Dispose();transfer=null;
                    check.IsEnabled=download.IsEnabled=true;
                    close.Content=en?"Close":"关闭";
                }
            };
            return dialog;
        }
    }
}
