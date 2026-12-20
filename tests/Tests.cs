using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.IO;
using System.Text;
using System.Collections.Generic;

namespace CClear
{
    partial class Desktop
    {
        void CheckView(ScanResult sample, string image, int width, int height)
        {
            result=sample; elapsed=Tests.Seconds;
            AcceptScan(); SetReady(true); Adapt(height+32); Render();
            var root=(FrameworkElement)Window.Content;
            root.Resources=Window.Resources;
            root.SetValue(TextBlock.FontFamilyProperty, Window.FontFamily);
            root.SetValue(TextBlock.FontSizeProperty, Window.FontSize);
            root.SetValue(TextBlock.ForegroundProperty, Window.Foreground);
            root.SetValue(Panel.BackgroundProperty,Window.Background);
            root.Measure(new Size(width,height));
            root.Arrange(new Rect(0,0,width,height)); root.UpdateLayout();
            var bitmap=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
            bitmap.Render(root);
            var png=new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap));
            using(var stream=File.Create(image)) png.Save(stream);
            Tests.Check(Report().Contains("NVIDIA") && Report().Contains("仅查看"),"report includes protected groups");
            Tests.Check(Csv("=cmd")=="\"'=cmd\"","export quotes formulas");
            Btn("Review").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Tests.Check(boxes.Keys.All(g=>g.Rule.Risk==Risk.Review),"review filter");
            Btn("Clear").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Tests.Check(!Btn("Clean").IsEnabled && result.Groups.All(g=>!g.Selected),"deselect");
            Btn("Recommend").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Tests.Check(!result.Groups.Any(g=>g.Selected && g.Rule.Risk!=Risk.Suggested),"recommend cannot select review or protected");
            Btn("Space").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Tests.Check(!Btn("Clean").IsEnabled && Rows.Children.Count>0,"analysis is read only");
            Btn("Large").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Tests.Check(!Btn("Clean").IsEnabled,"large files read only");
            Btn("Suggestions").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Btn("Graphics").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Tests.Check(boxes.Count>=2 && boxes.Keys.All(g=>g.Rule.Kind=="GPU"),"NVIDIA filter");
            Search.Text="no-such-item-43c3"; Render();
            Tests.Check(Rows.Children.Count==0,"search");
            ClearSearch(); Render();
            var panel=(StackPanel)((Border)Rows.Children[0]).Child;
            var more=(Button)((DockPanel)panel.Children[0]).Children.OfType<Button>().First();
            more.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Tests.Check(panel.Children.Count==2 && panel.Children[1].Visibility==Visibility.Visible,"expand detail");
            SetWorking(false); Btn("Scan").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Tests.Check(work.Cancel,"stop button");
            result=null; Finish(); Window.Close();
        }
        public static void Preview(ScanResult sample,string image,int width,int height)
        {
            new Desktop(false).CheckView(sample,image,width,height);
        }

        public static void Smoke()
        {
            var screen=new Desktop(true);
            screen.Window.ShowInTaskbar=false;
            screen.Window.Opacity=0;
            screen.Window.ShowActivated=false;
            var frame=new DispatcherFrame();
            var timeout=System.Diagnostics.Stopwatch.StartNew();
            var check=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(200) };
            check.Tick+=(s,e)=>{
                if (timeout.Elapsed.TotalSeconds>50 || (screen.result!=null && screen.work==null))
                    frame.Continue=false;
            };
            screen.Window.Show();
            check.Start();
            Dispatcher.PushFrame(frame);
            check.Stop();
            Tests.Check(screen.result!=null && screen.result.Root.Count>0 && screen.Rows.Children.Count>0,"auto-scan completed");
            Console.WriteLine("UI scan: {0} files in {1:0.0} s. {2} links/offline, {3} unavailable.",screen.result.Root.Count,screen.elapsed,screen.result.Links,screen.result.Denied);
            var listing=screen.result;
            screen.Window.Dispatcher.BeginInvoke(new Action(()=>{
                var dialog=screen.Window.OwnedWindows.Cast<Window>().First();
                dialog.Close();
            }));
            Tests.Check(!screen.Dialog("Preview","No disk changes",true),"confirmation dismissed without deleting");
            screen.Window.Close();
            Tests.Seconds=screen.elapsed;
            Preview(listing,@"build\Preview.png",1024,760);
            Preview(listing,@"build\Compact.png",814,545);
        }
    }

    static class Tests
    {
        [System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
        static extern bool CreateHardLink(string path,string original,IntPtr security);
        static string root, local, roaming, low;
        static int passed;
        public static double Seconds;
        const string cache=@"ProgramData\NVIDIA Corporation\NVIDIA app\UpdateFramework\ota-artifacts\grd\";
        const string first="1234567890abcdef1234567890abcdef";
        const string second="1234567890abcdef1234567890abcdee";
        static string Seed(string relative,bool old=true)
        {
            string path=Path.Combine(root,relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path,"fixture");
            if (old)
            {
                File.SetCreationTimeUtc(path,DateTime.UtcNow.AddDays(-45));
                File.SetLastWriteTimeUtc(path,DateTime.UtcNow.AddDays(-45));
            }
            return path;
        }
        public static void Check(bool ok,string what)
        {
            if(!ok) throw new Exception("FAILED: "+what);
            passed++;
        }
        static ScanResult Scan(Work job)
        {
            return new Scanner(new Catalog(root,local,roaming,low),job).Scan(root);
        }

        [STAThread]
        static int Main(string[] args)
        {
            try
            {
                var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
                if (args.Length==1 && args[0]=="smoke") { Desktop.Smoke(); return 0; }
                if (args.Length==2 && args[0]=="check-link")
                {
                    var link=new DirectoryInfo(args[1]);
                    Check((link.Attributes & FileAttributes.ReparsePoint)!=0,"fixture junction required");
                    var inspect=new Scanner(Catalog.Current(),new Work()).Scan(link.Parent.FullName);
                    Check(inspect.Links==1 && inspect.Root.Count==0,"skip junction when traversing parent");
                    Check(new Scanner(Catalog.Current(),new Work()).Scan(link.FullName).Root.Count==0,"skip junction as root");
                    Console.WriteLine("Junction tests passed");
                    return 0;
                }
                root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"sample-"+Guid.NewGuid().ToString("N"))+"\\";
                local=root+@"User\Local"; roaming=root+@"User\Roaming"; low=root+@"User\LocalLow";
                var keep=new List<string>();
                var candidates=new List<string>();
                candidates.Add(Seed(@"User\Local\Temp\old[1].tmp"));
                candidates.Add(Seed(@"User\Local\Google\Chrome\User Data\Profile 2\Cache\cache.bin"));
                candidates.Add(Seed(@"User\Local\Google\Chrome\User Data\Default\Code Cache\js\cache.bin"));
                candidates.Add(Seed(@"User\LocalLow\NVIDIA\DXCache\shader.bin"));
                candidates.Add(Seed(@"Windows\Logs\old.log"));
                candidates.Add(Seed(cache+first+@"\621.47-desktop-win11.exe"));
                candidates.Add(Seed(cache+@"post-processing\"+first+@"\Display.Driver\test.dll"));
                candidates.Add(Seed(cache+second+@"\621.24-desktop-win11.exe"));
                keep.Add(Seed(@"User\Local\FortniteGame\Saved\Demos\movie.replay"));
                keep.Add(Seed(@"User\Local\Temp\recent.tmp",false));
                keep.Add(Seed(@"User\Local\Temp\keep.doc"));
                keep.Add(Seed(@"Windows\Logs\recent.log",false));
                keep.Add(Seed(@"Windows\Temp\keep.doc"));
                keep.Add(Seed(@"Windows\Installer\special.msi"));
                keep.Add(Seed(@"Windows\System32\DriverStore\FileRepository\nv_dispi\test.dll"));
                keep.Add(Seed(@"$Recycle.Bin\keep.tmp"));
                keep.Add(Seed(@"User\Local\Google\Chrome\User Data\Profile 2\Service Worker\CacheStorage\offline.bin"));
                keep.Add(Seed(@"User\Local\Google\Chrome\User Data\Profile 2\Login Data"));
                keep.Add(Seed(@"User\Local\Google\Chrome\User Data\Profile 2\Bookmarks"));
                keep.Add(Seed(@"User\Local\JianyingPro\User Data\Projects\work.tmp"));
                keep.Add(Seed(cache+@"random\file.exe"));
                string locked=Seed(@"User\Local\Temp\locked.tmp");
                string changed=Seed(@"User\Local\Temp\changed.tmp");
                string replaced=Seed(@"User\Local\Temp\replaced.tmp");
                string blocked=Seed(@"User\Local\pip\cache\tmp.pkg");
                string hardlink=Seed(@"User\Local\Temp\shared.tmp");
                string other=root+@"User\shared.txt";
                Check(CreateHardLink(other,hardlink,IntPtr.Zero),"hard link fixture");
                keep.Add(hardlink);
                keep.Add(other);
                keep.AddRange(new[]{locked,changed,replaced,blocked});
                var sampleData=Scan(new Work());
                var groups=sampleData.Groups;
                Check(sampleData.Root.Count==candidates.Count+keep.Count,"enumerated file count");
                Check(sampleData.Unavailable==1 && !groups.SelectMany(g=>g.Files).Any(f=>f.Path==hardlink),"exclude hard links");
                Check(groups.Count(g=>g.Rule.Package!=null)==2 && groups.Any(g=>g.Rule.Title.Contains("621.47") && g.Count==2),"driver versions grouped correctly");
                Check(groups.Where(g=>g.Rule.Risk==Risk.View).All(g=>!g.Selected && g.Files.Count==0),"protected paths have no deletion list");
                Check(groups.Any(g=>g.Rule.Title.Contains("Chrome") && g.Count==2 && g.Paths.Count==2),"multiple browser profiles");
                Check(groups.Sum(g=>g.Files.Count)==candidates.Count+4,"only eligible paths");
                Check(groups.All(g=>!g.Selected || g.Rule.Risk==Risk.Suggested),"default selection");
                Check(groups.Any(g=>g.Selected),"suggested files preselected");
                Desktop.Preview(sampleData,@"build\TestView.png",1024,760);
                bool cancelled=false;
                try { Scan(new Work{Cancel=true}); } catch(OperationCanceledException) { cancelled=true; }
                Check(cancelled,"scan cancellation");
                foreach (var g in groups)
                {
                    g.Selected=true;
                    g.Rule.Blockers=g.Rule.Title.Contains("pip") ? new[]{System.Diagnostics.Process.GetCurrentProcess().ProcessName}:new string[0];
                }
                Check(Cleaner.Run(groups,new Work{Cancel=true}).Count==0 && candidates.All(File.Exists),"cleanup cancellation");
                keep.Add(Seed(@"User\Local\Temp\newly-created.tmp"));
                File.AppendAllText(changed,"changed");
                File.Move(replaced,replaced+".old"); Seed(@"User\Local\Temp\replaced.tmp");
                Cleanup stats;
                using (var handle=File.Open(locked,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
                    stats=Cleaner.Run(groups,new Work());
                Check(stats.Skipped==4 && stats.Count==candidates.Count && stats.Bytes==candidates.Count*7,"locked, altered, replaced, busy files skipped");
                Check(keep.All(File.Exists) && candidates.All(f=>!File.Exists(f)),"no unintended deletions");
                Check(Directory.Exists(local+@"\Temp"),"directory retained");
                Check(Cleaner.Run(groups,new Work()).Count==1,"only previously locked file eligible on retry");
                Check(Cleaner.Run(groups,new Work()).Count==0,"cannot re-delete missing files");
                Check(Scan(new Work()).Root.Count==keep.Count,"rescan after cleanup");
                foreach (var known in keep.Where(f=>f!=locked).Concat(new[]{replaced+".old"}))
                {
                    if (!known.StartsWith(root,StringComparison.OrdinalIgnoreCase) || new FileInfo(known).Length>32)
                        throw new Exception("unexpected file in fixture");
                    File.Delete(known);
                }
                foreach(var folder in Directory.GetDirectories(root,"*",SearchOption.AllDirectories).OrderByDescending(x=>x.Length))
                    Directory.Delete(folder,false);
                Directory.Delete(root,false);
                Console.WriteLine("Passed: "+passed);
                return 0;
            }
            catch(Exception ex) { Console.WriteLine(ex); return 1; }
        }
    }
}
