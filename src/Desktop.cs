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
[assembly: AssemblyVersion("0.1.0.0")]
[assembly: AssemblyFileVersion("0.1.0.0")]
[assembly: AssemblyInformationalVersion("0.1.0")]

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
                Window.Icon = BitmapFrame.Create(icon, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            Window.MaxHeight = Math.Max(585, SystemParameters.WorkArea.Height);
            Window.Width = Math.Min(Window.Width, SystemParameters.WorkArea.Width);
            Window.SizeChanged += (s,e)=>Adapt(e.NewSize.Height);
            Text("Mode").Text = Admin() ? "管理员模式" : "标准模式";
            pulse.Tick += (s,e)=>RefreshProgress();
            typing.Tick += (s,e)=>{ typing.Stop(); Render(); };
            Search.TextChanged += (s,e)=>{
                Text("Prompt").Visibility=Show(Search.Text.Length==0);
                if (!changing) { typing.Stop(); typing.Start(); }
            };
            foreach (var key in tabs)
            {
                string value=key;
                Btn(key).Click += (s,e)=>{ tab=value; ClearSearch(); Render(); };
            }
            foreach (var key in filters)
            {
                string value=key;
                var b=Btn(key);
                b.Margin=new Thickness(0,0,6,0);
                b.Padding=new Thickness(13,3,13,3);
                b.FontSize=13;
                b.Click += (s,e)=>{ filter=value; Render(); };
            }
            Btn("Back").Click += (s,e)=>{ if (trail.Count>1) trail.Pop(); ClearSearch(); Render(); };
            Btn("Scan").Click += (s,e)=>{
                if (work==null) StartScan();
                else { work.Cancel=true; Btn("Scan").IsEnabled=false; Text("ScanLabel").Text="停止中"; }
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

        void Adapt(double height)
        {
            bool small = height < 715;
            Get<Grid>("Header").Margin=small?new Thickness(30,8,30,8):new Thickness(30,20,30,16);
            Get<Border>("Summary").Padding=small?new Thickness(24,6,24,6):new Thickness(24,18,24,18);
            Get<Viewbox>("Ring").Width=Get<Viewbox>("Ring").Height=small?70:94;
            Get<Grid>("Nav").Margin=small?new Thickness(30,2,30,0):new Thickness(30,12,30,0);
            Get<DockPanel>("Toolbar").Margin=small?new Thickness(30,5,30,5):new Thickness(30,11,30,10);
            Get<Border>("Footer").Padding=small?new Thickness(30,7,30,7):new Thickness(30,15,30,15);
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
            Text("Free").Text=Size(free);
            Text("Capacity").Text="总容量 "+Size(capacity);
            Text("Percent").Text=ratio.ToString("0%");
            var arc=Get<System.Windows.Shapes.Path>("Arc");
            arc.Stroke=Color(ratio>=0.9 ? "#E68035" : "#2463EB");
            double angle=Math.Min(0.9999,ratio)*2*Math.PI;
            var path=new PathFigure { StartPoint=new Point(47,5.5), IsClosed=false };
            path.Segments.Add(new ArcSegment(new Point(47+41.5*Math.Sin(angle),47-41.5*Math.Cos(angle)),new Size(41.5,41.5),
                0,angle>Math.PI,SweepDirection.Clockwise,true));
            arc.Data=new PathGeometry(new[]{path});
        }

        void ClearSearch()
        {
            changing=true; Search.Clear(); typing.Stop(); changing=false;
        }
        void SetWorking(bool clean)
        {
            cleaning=clean;
            work=new Work();
            SetReady(false);
            Btn("Scan").IsEnabled=true;
            Text("ScanLabel").Text=clean ? "停止清理" : "取消扫描";
            Search.IsEnabled=false;
            ClearSearch();
            foreach (var key in tabs.Concat(filters)) Btn(key).IsEnabled=false;
            Btn("Back").IsEnabled=false;
            Btn("Clean").IsEnabled=false;
            Text("Found").Text=Text("Gpu").Text="—";
            Text("FoundNote").Text=clean?"正在处理已选文件":"正在统计";
            Text("GpuNote").Text="已排除驱动仓库";
            Rows.Children.Clear(); boxes.Clear();
            Get<StackPanel>("Empty").Visibility=Visibility.Visible;
            Text("EmptyIcon").Text=clean?"\uE74D":"\uE721";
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
            Text("Status").Text=(cleaning ? String.Format("已处理 {0:N0} / {1:N0} 个文件", work.Done,total)
                : String.Format("已扫描 {0:N0} 个文件",work.Done)) + "    ·    " + watch.Elapsed.TotalSeconds.ToString("0.0")+" 秒";
            if (cleaning && total>0) Get<ProgressBar>("Progress").Value=100d*work.Done/total;
        }

        void Finish()
        {
            watch.Stop(); pulse.Stop(); work=null;
            if (closing) { Window.Close(); return; }
            foreach (var key in tabs.Concat(filters)) Btn(key).IsEnabled=true;
            Btn("Scan").IsEnabled=Btn("Back").IsEnabled=Search.IsEnabled=true;
            Text("ScanLabel").Text="重新扫描";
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
                Text("FoundNote").Text="等待扫描";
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
            Text("Found").Text=Size(result.Selectable);
            Text("FoundNote").Text=String.Format("{0} 项推荐  ·  {1} 项需确认",result.Groups.Count(g=>g.Rule.Risk==Risk.Suggested),
                result.Groups.Count(g=>g.Rule.Risk==Risk.Review));
            var gpu=result.Groups.Where(g=>g.CanSelect && g.Rule.Kind=="GPU").ToArray();
            Text("Gpu").Text=Size(gpu.Sum(g=>g.Bytes));
            Text("GpuNote").Text=gpu.Count(g=>g.Rule.Package!=null)+" 份安装缓存  ·  不含驱动仓库";
            Text("GpuNote").ToolTip=Text("GpuNote").Text;
            Text("Status").Text=String.Format("扫描 {0:N0} 个文件    ·    {1:0.0} 秒    ·    跳过 {2:N0} 处    ·    容量按文件大小估算",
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
                result.Issues.Count>0?"部分未读取路径\n"+String.Join("\n",result.Issues):""),false);
        }

        bool Dialog(string header, string message, bool confirm)
        {
            var d=new Window { Title=header, Owner=Window, Icon=Window.Icon, WindowStartupLocation=WindowStartupLocation.CenterOwner,
                Width=540,Height=confirm?435:400,MinHeight=300,MinWidth=390,FontFamily=Window.FontFamily,FontSize=14,
                Resources=Window.Resources,Background=Brushes.White,ShowInTaskbar=false };
            var body=new DockPanel { Margin=new Thickness(24) };
            d.Content=body;
            var heading=new TextBlock { Text=header,FontSize=21,FontWeight=FontWeights.SemiBold,Foreground=Color("#172A47"),Margin=new Thickness(0,0,0,18) };
            DockPanel.SetDock(heading,Dock.Top); body.Children.Add(heading);
            var actions=new StackPanel { Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,16,0,0) };
            DockPanel.SetDock(actions,Dock.Bottom); body.Children.Add(actions);
            var cancel=new Button { Content=confirm?"取消":"关闭",IsCancel=true,MinWidth=85 };
            actions.Children.Add(cancel);
            cancel.Click += (s,e)=>{ if (d.IsVisible) d.DialogResult=false; };
            if (confirm)
            {
                var yes=new Button { Content="确认永久删除", Background=Color("#C13E36"), Foreground=Brushes.White, BorderThickness=new Thickness(0),Margin=new Thickness(12,0,0,0) };
                actions.Children.Add(yes); yes.Click += (s,e)=>d.DialogResult=true;
            }
            body.Children.Add(new TextBox { Text=message,TextWrapping=TextWrapping.Wrap,IsReadOnly=true,IsReadOnlyCaretVisible=false,
                VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Foreground=Color("#405573"),BorderThickness=new Thickness(0) });
            return d.ShowDialog()==true;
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
