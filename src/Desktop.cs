using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Security.Principal;
using Microsoft.Win32;
using System.Reflection;
using System.Windows.Automation;
using System.Threading;
using System.Runtime.InteropServices;

[assembly: AssemblyTitle("CClear")]
[assembly: AssemblyProduct("CClear")]
[assembly: AssemblyVersion("0.2.0.0")]
[assembly: AssemblyFileVersion("0.2.0.0")]
[assembly: AssemblyInformationalVersion("0.2.0")]

namespace CClear
{
    partial class Desktop
    {
        public readonly Window Window;
        ScanResult result;
        Work work;
        readonly DispatcherTimer pulse = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        readonly DispatcherTimer typing = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(230) };
        readonly Stopwatch watch = new Stopwatch();
        readonly string[] filters = {"All","Suggested","Review","Graphics","View","Chosen"};
        readonly string[] tabs = {"Suggestions","Space","Large"};
        readonly Stack<Entry> trail = new Stack<Entry>();
        readonly Dictionary<Group,CheckBox> boxes = new Dictionary<Group,CheckBox>();
        readonly HashSet<Group> busy = new HashSet<Group>();
        string tab="Suggestions", filter="All";
        bool cleaning, closing, changing;
        int total;
        double elapsed;

        static Brush Color(string code) { return (Brush)new BrushConverter().ConvertFromString(code); }
        static Visibility Show(bool visible) { return visible ? Visibility.Visible : Visibility.Collapsed; }
        static string Size(long n)
        {
            if (n < 1024) return n+" B";
            if (n < 1048576) return (n/1024d).ToString("0.#")+" KB";
            if (n < 1073741824) return (n/1048576d).ToString("0.##")+" MB";
            return (n/1073741824d).ToString("0.00")+" GB";
        }
        T Get<T>(string name) where T:FrameworkElement { return (T)Window.FindName(name); }
        Button Btn(string name) { return Get<Button>(name); }
        TextBlock Text(string name) { return Get<TextBlock>(name); }
        TextBox Search { get { return Get<TextBox>("Search"); } }
        StackPanel Rows { get { return Get<StackPanel>("Rows"); } }
        static bool Admin()
        {
            using (var id=WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
        public Desktop(bool start)
        {
            using (var xaml = Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))
                Window = (Window)XamlReader.Load(xaml);
            using (var icon = Assembly.GetExecutingAssembly().GetManifestResourceStream("clean.ico"))
            {
                var frames = new IconBitmapDecoder(icon,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad).Frames;
                Window.Icon = frames.Last();
                Get<Image>("AppIcon").Source = Window.Icon;
            }
            using (var image = Assembly.GetExecutingAssembly().GetManifestResourceStream("Bubble.png"))
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.DecodePixelWidth = 840;
                bitmap.StreamSource = image;
                bitmap.EndInit();
                bitmap.Freeze();
                Get<Image>("Buddy").Source = bitmap;
            }
            ConfigureTitleBar();
            Window.Height = Math.Min(Window.Height,SystemParameters.WorkArea.Height);
            Window.Width = Math.Min(Window.Width, SystemParameters.WorkArea.Width);
            Window.SizeChanged += (s,e)=>Adapt(e.NewSize.Height,e.NewSize.Width);
            Text("Mode").Text = Admin() ? "管理员模式" : "标准模式";
            pulse.Tick += (s,e)=>RefreshProgress();
            typing.Tick += (s,e)=>{ typing.Stop(); Render(); };
            Search.TextChanged += (s,e)=>{
                Text("Prompt").Visibility=Show(Search.Text.Length==0);
                Btn("ResetSearch").Visibility=Show(Search.Text.Length!=0);
                if (!changing) { typing.Stop(); typing.Start(); }
            };
            Btn("ResetSearch").Click += (s,e)=>{ ClearSearch(); Render(); Search.Focus(); };
            foreach (var key in tabs)
            {
                string value=key;
                Btn(key).Click += (s,e)=>{ tab=value; ClearSearch(); Render(); };
            }
            foreach (var key in filters)
            {
                string value=key;
                var b=Btn(key);
                b.Margin=new Thickness(0,0,3,0);
                b.Padding=new Thickness(13,3,13,3);
                b.FontSize=13;
                b.Click += (s,e)=>{ filter=value; Render(); };
            }
            Btn("Back").Click += (s,e)=>{ if (trail.Count>1) trail.Pop(); ClearSearch(); Render(); };
            Btn("OpenCurrent").Click += (s,e)=>{
                if (tab=="Space" && trail.Count>0 && work==null) RevealPath(trail.Peek().Path,true);
            };
            Btn("Scan").Click += (s,e)=>{
                if (work==null) StartScan();
                else { work.Cancel=true; Btn("Scan").IsEnabled=false; ScanButton("停止中","CharMultiplyL"); }
            };
            Btn("Recommend").Click += (s,e)=>SelectRecommended(true);
            Btn("Recommend").ToolTip="替换全部选择，只保留当前可用的推荐项（包括筛选外的项目）";
            Btn("Clear").ToolTip="取消所有分类中的勾选";
            Btn("Clear").Click += (s,e)=>SelectRecommended(false);
            Btn("Clean").Click += (s,e)=>Confirm();
            Btn("Details").Click += (s,e)=>ShowDetails();
            Btn("Storage").Click += (s,e)=>Launch("ms-settings:storagesense");
            Btn("Export").Click += (s,e)=>Export();
            Window.Closing += (s,e)=>{
                if (work == null) return;
                closing=true; work.Cancel=true; e.Cancel=true;
            };
            UpdateDisk();
            Render();
            if (start) Window.ContentRendered += (s,e)=>{ if (work==null && result==null && !closing) StartScan(); };
        }

        readonly WindowChrome chrome = new WindowChrome { CaptionHeight=60 };

        static void AttachChrome(Window window, Grid surface, Border backdrop, WindowChrome frame, double radius)
        {
            // A Win32 rounded region is binary. Let WPF composite the curve with per-pixel alpha.
            window.WindowStyle=WindowStyle.None;
            window.AllowsTransparency=true;
            window.Background=Brushes.Transparent;
            frame.GlassFrameThickness=new Thickness(0);
            frame.ResizeBorderThickness=new Thickness(6);
            frame.UseAeroCaptionButtons=false;
            frame.CornerRadius=new CornerRadius(0);
            WindowChrome.SetWindowChrome(window,frame);
            backdrop.CornerRadius=new CornerRadius(radius);
            window.StateChanged+=(s,e)=>backdrop.CornerRadius=
                new CornerRadius(window.WindowState==WindowState.Maximized?0:radius);

            // The rounded window region cuts away the original 6 x 6 diagonal resize targets.
            foreach (var direction in new[]{ResizeGripDirection.TopLeft,ResizeGripDirection.TopRight,
                ResizeGripDirection.BottomLeft,ResizeGripDirection.BottomRight})
            {
                bool left=direction==ResizeGripDirection.TopLeft || direction==ResizeGripDirection.BottomLeft;
                bool top=direction==ResizeGripDirection.TopLeft || direction==ResizeGripDirection.TopRight;
                var grip=new Border {
                    Width=radius/2+2,Height=radius/2+2,Background=Brushes.Transparent,
                    HorizontalAlignment=left?HorizontalAlignment.Left:HorizontalAlignment.Right,
                    VerticalAlignment=top?VerticalAlignment.Top:VerticalAlignment.Bottom
                };
                WindowChrome.SetResizeGripDirection(grip,direction);
                surface.Children.Add(grip);
                window.StateChanged+=(s,e)=>grip.Visibility=Show(window.WindowState==WindowState.Normal);
            }
        }

        void ConfigureTitleBar()
        {
            AttachChrome(Window,Get<Grid>("Surface"),Get<Border>("Backdrop"),chrome,32);
            WindowChrome.SetIsHitTestVisibleInChrome(Get<Border>("Nav"),true);
            WindowChrome.SetIsHitTestVisibleInChrome(Get<StackPanel>("Actions"),true);
            Btn("Minimize").Click+=(s,e)=>SystemCommands.MinimizeWindow(Window);
            Btn("Maximize").Click+=(s,e)=>{
                if (Window.WindowState==WindowState.Maximized) SystemCommands.RestoreWindow(Window);
                else SystemCommands.MaximizeWindow(Window);
            };
            Btn("CloseWindow").Click+=(s,e)=>Window.Close();
            Window.StateChanged+=(s,e)=>{
                bool max=Window.WindowState==WindowState.Maximized;
                Get<Grid>("Layout").Margin=max?SystemParameters.WindowResizeBorderThickness:new Thickness(0);
                Btn("Maximize").ToolTip=max?"还原":"最大化";
                AutomationProperties.SetName(Btn("Maximize"),(string)Btn("Maximize").ToolTip);
                Get<ContentControl>("MaxIcon").Content=IconData(max?"Copy":"ShapeSquare");
            };
            ScanButton("重新扫描","Refresh");
        }

        void ScanButton(string label,string icon)
        {
            Text("ScanLabel").Text=label;
            Btn("Scan").ToolTip=label;
            AutomationProperties.SetName(Btn("Scan"),label);
            Get<ContentControl>("ScanIcon").Content=IconData(icon);
        }

        void Adapt(double height, double width)
        {
            bool narrow=width<955, small=height<715;
            chrome.CaptionHeight=small?49:56;
            Get<Grid>("Header").Margin=new Thickness(narrow?18:28,small?9:15,12,0);
            Text("ScanLabel").Visibility=Show(!narrow);
            Get<ContentControl>("ScanIcon").Margin=new Thickness(0,0,narrow?0:7,0);
            Btn("Scan").Padding=new Thickness(narrow?8:13,7,narrow?8:13,7);
            Get<Grid>("Summary").Height=Math.Max(124,Math.Min(208,(height-585)*.34+124));
            Get<Grid>("Summary").Margin=narrow?new Thickness(29,2,22,0):new Thickness(49,2,37,0);
            Get<Border>("Sheet").Margin=new Thickness(narrow?16:28,0,narrow?16:28,0);
            Get<Border>("SearchBox").Width=narrow?174:219;
            Get<DockPanel>("Toolbar").Margin=small?new Thickness(14,8,14,6):new Thickness(21,18,21,13);
            Get<DockPanel>("Info").Margin=small?new Thickness(23,3,20,4):new Thickness(36,8,30,10);
            Get<Border>("Footer").Padding=small?new Thickness(16,8,16,8):new Thickness(24,16,24,16);
            Text("Found").FontSize=small?39:narrow?45:54;
            Text("Unit").FontSize=small?18:23;
            foreach (var key in filters) Btn(key).Padding=new Thickness(narrow?9:13,4,narrow?9:13,4);
            foreach (var key in tabs) Btn(key).Padding=new Thickness(narrow?11:17,8,narrow?11:17,8);
        }

        static long FreeSpace()
        {
            try { return new DriveInfo("C").AvailableFreeSpace; }
            catch (IOException) { return -1; }
        }

        void UpdateDisk()
        {
            var disk = new DriveInfo("C");
            long capacity=disk.TotalSize, free=disk.AvailableFreeSpace;
            double ratio = 1.0 - (double)free / capacity;
            Text("Free").Text="可用 "+Size(free);
            Text("Capacity").Text="共 "+Size(capacity);
            Text("Percent").Text="已用 "+ratio.ToString("0%");
            Text("Percent").Foreground=Color(ratio>=.9?"#B34629":"#485578");
            var columns=((Grid)Get<Border>("UsedBar").Parent).ColumnDefinitions;
            columns[0].Width=new GridLength(ratio,GridUnitType.Star);
            columns[1].Width=new GridLength(1.0-ratio,GridUnitType.Star);
        }

        void ClearSearch()
        {
            changing=true; Search.Clear(); typing.Stop(); changing=false;
        }
        void AnimateBuddy(bool scanning)
        {
            var art=Get<Image>("Buddy");
            if (!scanning || !SystemParameters.ClientAreaAnimation)
            {
                var previous=art.RenderTransform as ScaleTransform;
                if (previous!=null) previous.BeginAnimation(ScaleTransform.ScaleYProperty,null);
                art.RenderTransform=Transform.Identity;
                return;
            }
            var scale=new ScaleTransform();
            art.RenderTransformOrigin=new Point(.5,1);
            art.RenderTransform=scale;
            scale.BeginAnimation(ScaleTransform.ScaleYProperty,
                new DoubleAnimation(1,.969,TimeSpan.FromMilliseconds(780)) {
                    EasingFunction=new SineEase { EasingMode=EasingMode.EaseInOut },
                    AutoReverse=true, RepeatBehavior=RepeatBehavior.Forever
                });
        }
        void SetWorking(bool clean)
        {
            cleaning=clean;
            AnimateBuddy(!clean);
            work=new Work();
            SetReady(false);
            Btn("Scan").IsEnabled=true;
            ScanButton(clean ? "停止清理" : "取消扫描","CharMultiplyL");
            Search.IsEnabled=false;
            ClearSearch();
            foreach (var key in tabs.Concat(filters)) Btn(key).IsEnabled=false;
            Btn("Back").IsEnabled=false;
            Btn("Clean").IsEnabled=false;
            Text("Unit").Text="个";
            Text("Gpu").Text="";
            Text("HeroLabel").Text=clean?"已处理文件":"已扫描文件";
            Text("Hint").Text="";
            Btn("OpenCurrent").Visibility=Visibility.Collapsed;
            if (!clean) Btn("Chosen").Content="已选 0";
            Text("GpuNote").Text=clean?"核对选中的文件":"泡泡正在整理清单";
            Get<StackPanel>("GpuSummary").ToolTip=null;
            Rows.Children.Clear(); boxes.Clear();
            Get<StackPanel>("Empty").Visibility=Visibility.Visible;
            Get<ContentControl>("EmptyIcon").Content=IconData(clean?"DeleteTrash":"ScanSearch");
            Text("EmptyTitle").Text=clean?"正在清理":"正在扫描 C 盘";
            var bar=Get<ProgressBar>("Progress");
            bar.Visibility=Visibility.Visible; bar.IsIndeterminate=!clean; bar.Value=0;
            watch.Restart();
            pulse.Start(); RefreshProgress();
        }

        void SetReady(bool ready)
        {
            foreach (string name in new[]{"Export","Details","Recommend","Clear"})
                Btn(name).IsEnabled=ready;
        }

        void RefreshProgress()
        {
            if (work==null) return;
            Text("EmptyNote").Text=work.Location;
            Text("Found").Text=work.Done.ToString("N0");
            Text("Status").Text=(cleaning ? String.Format("共 {0:N0} 个文件",total)
                : "扫描期间不会删除文件") + "    ·    " + watch.Elapsed.TotalSeconds.ToString("0.0")+" 秒";
            if (cleaning && total>0) Get<ProgressBar>("Progress").Value=100d*work.Done/total;
        }

        void Finish()
        {
            watch.Stop(); pulse.Stop(); work=null;
            AnimateBuddy(false);
            if (closing) { Window.Close(); return; }
            foreach (var key in tabs.Concat(filters)) Btn(key).IsEnabled=true;
            Btn("Scan").IsEnabled=Btn("Back").IsEnabled=Search.IsEnabled=true;
            ScanButton("重新扫描","Refresh");
            SetReady(result!=null);
            UpdateDisk(); Render();
        }

        async void StartScan()
        {
            if (work!=null) return;
            result=null; trail.Clear(); busy.Clear();
            Text("Count").Text="已选 0 项"; Text("Size").Text="0 B";
            SetWorking(false);
            string problem=null;
            try
            {
                var job=work;
                result=await Task.Run(()=>new Scanner(Catalog.Current(),job).Scan(@"C:\"));
                if (job.Cancel) { result=null; throw new OperationCanceledException(); }
                elapsed=watch.Elapsed.TotalSeconds;
                AcceptScan();
            }
            catch (OperationCanceledException) { problem="扫描已取消，未清理文件"; }
            catch (Exception e) { result=null; problem="扫描未完成  ·  "+e.Message; }
            Finish();
            if (!closing && problem!=null)
            {
                Text("EmptyTitle").Text=Text("Status").Text=problem;
                Text("EmptyNote").Text="点击右上角重新扫描";
                Text("HeroLabel").Text="等待扫描";
                Text("Found").Text="—";
                Text("Unit").Text="";
                Text("GpuNote").Text="点击重新扫描以更新清单";
            }
        }

        void AcceptScan()
        {
            trail.Clear(); trail.Push(result.Root);
            busy.Clear();
            foreach (var group in result.Groups.Where(g=>g.CanSelect))
            {
                if (Cleaner.Busy(group.Rule)) { group.Selected=false; busy.Add(group); }
            }
            Text("HeroLabel").Text="清理候选总量";
            string[] size=Size(result.Selectable).Split(' ');
            Text("Found").Text=size[0];
            Text("Unit").Text=size[1];
            var gpu=result.Groups.Where(g=>g.CanSelect && g.Rule.Kind=="GPU").ToArray();
            Text("Gpu").Text=Size(gpu.Sum(g=>g.Bytes));
            Text("GpuNote").Text="其中 NVIDIA 缓存";
            Get<StackPanel>("GpuSummary").ToolTip=gpu.Count(g=>g.Rule.Package!=null)+" 份安装缓存，不含驱动仓库";
            Text("Status").Text=String.Format("已扫描 {0:N0} 个文件    ·    {1:0.0} 秒    ·    跳过 {2:N0} 处",
                result.Root.Count,elapsed,result.Denied+result.Links+result.Unavailable);
        }

        void SelectRecommended(bool select)
        {
            foreach(var g in result.Groups) g.Selected=select && g.Rule.Risk==Risk.Suggested && !busy.Contains(g);
            if (filter=="Chosen") Render();
            else
            {
                foreach(var pair in boxes) pair.Value.IsChecked=pair.Key.Selected;
                UpdateSelected();
            }
        }
        void UpdateSelected()
        {
            var chosen=result==null ? new Group[0] : result.Groups.Where(g=>g.Selected && g.CanSelect).ToArray();
            Text("Count").Text="已选 "+chosen.Length+" 项";
            Btn("Chosen").Content="已选 "+chosen.Length;
            int hidden=chosen.Count(g=>!boxes.ContainsKey(g));
            if (tab=="Suggestions" && hidden>0) Text("Count").Text+="（含隐藏 "+hidden+" 项）";
            Text("Size").Text=Size(chosen.Sum(g=>g.Bytes));
            Btn("Clean").IsEnabled=chosen.Length>0 && tab=="Suggestions" && work==null;
            Btn("Clear").IsEnabled=chosen.Length>0;
            Btn("Recommend").IsEnabled=result!=null && result.Groups.Any(g=>g.Rule.Risk==Risk.Suggested && !busy.Contains(g));
        }

        void Confirm()
        {
            if (result==null || work!=null) return;
            var chosen=result.Groups.Where(g=>g.Selected && g.CanSelect).ToArray();
            if (chosen.Length==0) return;
            var summary=new StringBuilder();
            foreach (var g in chosen)
                summary.AppendLine((g.Rule.Risk==Risk.Review ? "需确认    " : "推荐        ")+g.Rule.Title+"    "+Size(g.Bytes));
            summary.AppendLine("\n将永久删除上述项目中的 "+chosen.Sum(g=>g.Count).ToString("N0")+" 个文件，不经过回收站。正在使用或已变更的文件会跳过。");
            if (chosen.Any(g=>g.Rule.Risk==Risk.Review))
                summary.AppendLine("\n请确认已保存工作、退出相关应用，并且无需使用选中的安装包。删除缓存后可能需要重新下载或编译。");
            if (Dialog("确认清理  ·  "+Size(chosen.Sum(g=>g.Bytes)), summary.ToString(), true)) StartClean(chosen);
        }

        async void StartClean(Group[] chosen)
        {
            total=chosen.Sum(g=>g.Count);
            SetWorking(true);
            long before=FreeSpace();
            string summary;
            bool incomplete=false;
            try
            {
                var job=work;
                var answer=await Task.Run(()=>Cleaner.Run(chosen,job));
                long after=FreeSpace();
                summary=String.Format("成功删除 {0:N0} 个文件，合计 {1}。\n跳过 {2:N0} 个，未处理 {3:N0} 个。",
                    answer.Count, Size(answer.Bytes),answer.Skipped, answer.Total-answer.Skipped-answer.Count);
                foreach(var pair in answer.Reasons) summary+="\n"+pair.Key+"    "+pair.Value.ToString("N0")+" 个";
                if (before>=0 && after>=0)
                    summary+="\n\nC 盘可用空间变化    "+(after>=before?"+":"−")+Size(Math.Abs(after-before))+"\n可用空间也会受其他应用读写影响。";
            }
            catch(Exception e) { incomplete=true; summary="清理中断，部分文件可能已删除。\n"+e.Message; }
            bool stopped=work.Cancel;
            result=null; trail.Clear(); tab="Suggestions"; filter="All";
            Finish();
            if (closing) return;
            Dialog(stopped || incomplete?"清理已停止":"清理结果",summary,false);
            StartScan();
        }

        void ShowDetails()
        {
            Dialog("扫描详情",String.Format(
                "已扫描 {0:N0} 个文件，耗时 {1:0.0} 秒。\n大于等于 100 MB 的文件共 {2:N0} 个，最多展示 300 个。\n\n链接与离线项    {3:N0} 处\n无权限或读取失败    {4:N0} 处\n无法核验或存在硬链接的候选文件    {5:N0} 个\n\n目录和大文件按逻辑大小统计，共享文件可能重复计入。清理列表仅统计通过检查的文件，实际释放空间以磁盘变化为准。\n\n{6}",
                result.Root.Count,elapsed,result.BigCount,result.Links,result.Denied,result.Unavailable,
                result.Issues.Count>0?"部分未读取路径\n"+String.Join("\n",result.Issues):""),false,showCredits:true);
        }

        bool Dialog(string header, string message, bool confirm, Window owner=null,bool showCredits=false)
        {
            var d=new Window { Title=header, Owner=owner??Window, Icon=Window.Icon, WindowStartupLocation=WindowStartupLocation.CenterOwner,
                Width=540,Height=confirm?435:400,MinHeight=300,MinWidth=390,FontFamily=Window.FontFamily,FontSize=14,
                Resources=Window.Resources,ShowInTaskbar=false };
            var body=new DockPanel { Margin=new Thickness(24,14,24,22) };
            d.StateChanged+=(s,e)=>body.Margin=d.WindowState==WindowState.Maximized?
                new Thickness(34,24,34,32):new Thickness(24,14,24,22);
            var backdrop=new Border { Background=Color("#F1F6FF") };
            var surface=new Grid { Children={backdrop,body} };
            d.Content=surface;
            AttachChrome(d,surface,backdrop,new WindowChrome { CaptionHeight=confirm?46:66 },22);
            var heading=new DockPanel { Margin=new Thickness(0,0,0,12) };
            var close=new Button { Content=Icon("CharMultiplyL",17),Style=(Style)Window.Resources["CaptionButton"],
                VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(10,0,-11,0),ToolTip="关闭" };
            WindowChrome.SetIsHitTestVisibleInChrome(close,true);
            AutomationProperties.SetName(close,"关闭");
            close.Click+=(s,e)=>d.Close();
            Right(heading,close);
            if (!confirm)
            {
                var art=new Image { Source=Get<Image>("Buddy").Source,Height=55,Width=88,Margin=new Thickness(10,0,0,0) };
                RenderOptions.SetBitmapScalingMode(art,BitmapScalingMode.HighQuality);
                Right(heading,art);
            }
            var title=Label(header,20,"#1C284D",true);
            title.ToolTip=header;
            heading.Children.Add(title);
            DockPanel.SetDock(heading,Dock.Top); body.Children.Add(heading);
            var actions=new StackPanel { Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,16,0,0) };
            DockPanel.SetDock(actions,Dock.Bottom); body.Children.Add(actions);
            if (showCredits)
            {
                var credits=new Button { Content="图标许可",Style=(Style)Window.Resources["Quiet"],Margin=new Thickness(0,0,10,0) };
                credits.Click+=(s,e)=>{
                    using (var reader=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("QingIcon.txt")))
                        Dialog("QingIcon",reader.ReadToEnd(),false,d);
                };
                actions.Children.Add(credits);
            }
            var cancel=new Button { Content=confirm?"取消":"关闭",IsCancel=true,MinWidth=85 };
            actions.Children.Add(cancel);
            cancel.Click += (s,e)=>{ if (d.IsVisible) d.DialogResult=false; };
            if (confirm)
            {
                var yes=new Button { Content="确认永久删除", Background=Color("#C13E36"), Foreground=Brushes.White, BorderThickness=new Thickness(0),Margin=new Thickness(12,0,0,0) };
                actions.Children.Add(yes); yes.Click += (s,e)=>d.DialogResult=true;
            }
            var content=new TextBox { Text=message,TextWrapping=TextWrapping.Wrap,IsReadOnly=true,IsReadOnlyCaretVisible=false,
                VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Foreground=Color("#344563"),BorderThickness=new Thickness(0),Background=Brushes.Transparent };
            TextBlock.SetLineHeight(content,23);
            body.Children.Add(new Border { Background=Brushes.White,CornerRadius=new CornerRadius(15),Padding=new Thickness(15),Child=content });
            return d.ShowDialog()==true;
        }

        [DllImport("shell32.dll", CharSet=CharSet.Unicode, ExactSpelling=true, PreserveSig=false)]
        static extern void SHParseDisplayName(string path, IntPtr context, out IntPtr pidl, uint attributes, IntPtr result);
        [DllImport("shell32.dll", ExactSpelling=true, PreserveSig=false)]
        static extern void SHOpenFolderAndSelectItems(IntPtr pidl, uint count, IntPtr children, uint flags);

        static void OpenInExplorer(string path, bool folder)
        {
            if (folder)
            {
                Process.Start(new ProcessStartInfo(path){ UseShellExecute=true, Verb="explore" });
                return;
            }
            // A single absolute PIDL selects the file in its parent without invoking its file association.
            IntPtr pidl=IntPtr.Zero;
            try
            {
                SHParseDisplayName(path,IntPtr.Zero,out pidl,0,IntPtr.Zero);
                SHOpenFolderAndSelectItems(pidl,0,IntPtr.Zero,0);
            }
            finally { Marshal.FreeCoTaskMem(pidl); }
        }

        void RevealPath(string path,bool folder)
        {
            try
            {
                var attributes=File.GetAttributes(path);
                if ((attributes & (FileAttributes.ReparsePoint|FileAttributes.Offline))!=0 ||
                    ((attributes & FileAttributes.Directory)!=0)!=folder)
                    throw new IOException("路径类型已改变或已离线。");
                OpenInExplorer(path,folder);
            }
            catch (Exception ex)
            {
                Dialog("无法在资源管理器中打开",path+"\n\n"+ex.Message+"\n请检查访问权限或重新扫描。",false);
            }
        }

        void Launch(string value)
        {
            try { Process.Start(new ProcessStartInfo(value){UseShellExecute=true}); }
            catch(Exception ex) { Dialog("无法打开",ex.Message,false); }
        }
        static string Level(Group g) { return g.Rule.Risk==Risk.View ? "仅查看" : g.Rule.Risk==Risk.Review ? "需确认" : "推荐"; }
        static string Csv(string text)
        {
            if (text.TrimStart().Length>0 && "=+-@".Contains(text.TrimStart()[0])) text="'"+text;
            return "\""+text.Replace("\"","\"\"")+"\"";
        }
        string Report()
        {
            var content=new StringBuilder("类型,名称,字节数,文件数,路径,说明\r\n");
            foreach(var g in result.Groups)
                content.AppendLine(String.Join(",",Level(g),Csv(g.Rule.Title),g.Bytes,g.Count,Csv(String.Join(" | ",g.Paths)),Csv(g.Rule.Note)));
            foreach(var item in result.Big)
                content.AppendLine(String.Join(",","大文件",Csv(item.Name),item.Bytes,1,Csv(item.Path),"仅查看"));
            return content.ToString();
        }
        void Export()
        {
            var picker=new SaveFileDialog { FileName="C盘扫描-"+DateTime.Now.ToString("yyyyMMdd-HHmm"),Filter="CSV 报告|*.csv",DefaultExt=".csv",AddExtension=true };
            if (picker.ShowDialog(Window)!=true) return;
            try
            {
                File.WriteAllText(picker.FileName,Report(),new UTF8Encoding(true));
                Text("Status").Text="已导出分类与大文件清单    "+picker.FileName;
            }
            catch (Exception e) { Dialog("导出失败",e.Message,false); }
        }
    }
}
