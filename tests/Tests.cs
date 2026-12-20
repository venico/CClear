using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Windows.Interop;
using System.Windows.Shell;
using System.Runtime.InteropServices;
using System.IO;
using System.Text;
using System.Collections.Generic;

namespace CClear
{
    partial class Desktop
    {
        static void Capture(FrameworkElement root,string image,int width,int height)
        {
            root.Measure(new Size(width,height));
            root.Arrange(new Rect(0,0,width,height)); root.UpdateLayout();
            var bitmap=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
            bitmap.Render(root);
            CheckAlpha(bitmap,32);
            var png=new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap));
            using(var stream=File.Create(image)) png.Save(stream);
        }

        StackPanel ExpandFirst()
        {
            var panel=(StackPanel)((Border)Rows.Children[0]).Child;
            var more=((DockPanel)panel.Children[0]).Children.OfType<Button>().First();
            more.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Tests.Check(panel.Children.Count==2 && panel.Children[1].Visibility==Visibility.Visible,"expand detail");
            return (StackPanel)panel.Children[1];
        }

        void CheckView(ScanResult sample, string image, int width, int height, bool fixture)
        {
            result=sample; elapsed=Tests.Seconds;
            AcceptScan(); SetReady(true); Adapt(height,width); Render();
            var root=(FrameworkElement)Window.Content;
            root.Resources=Window.Resources;
            root.SetValue(TextBlock.FontFamilyProperty, Window.FontFamily);
            root.SetValue(TextBlock.FontSizeProperty, Window.FontSize);
            root.SetValue(TextBlock.ForegroundProperty, Window.Foreground);
            Capture(root,image,width,height);
            // A real C: may not have the fixture's NVIDIA or protected groups.
            Tests.Check(Get<Image>("Buddy").Source!=null && Get<Image>("Buddy").ActualHeight>100,"embedded mascot visible");
            Tests.Check(Get<Image>("AppIcon").Source==Window.Icon && Window.Icon.Width>0,"same mascot as shell");
            Tests.Check(Get<Border>("Nav").ActualWidth>=Get<Border>("Nav").Child.DesiredSize.Width,"navigation fits header");
            Tests.Check(glyphs.Values.All(v=>IconData(v)!=null) && Get<ContentControl>("ScanIcon").Content!=null,"QingIcon resources");
            if (!fixture)
            {
                if (Rows.Children.Count>0)
                {
                    ExpandFirst();
                    Capture(root,Path.ChangeExtension(image,"expanded.png"),width,height);
                }
                Window.Close();
                return;
            }
            var scroll=Get<ScrollViewer>("Scroll");
            scroll.PageDown(); root.UpdateLayout();
            Tests.Check(scroll.VerticalOffset>0,"scroll through results");
            Tests.Check(Report().Contains("NVIDIA") && Report().Contains("仅查看"),"report includes protected groups");
            Tests.Check(Csv("=cmd")=="\"'=cmd\"","export quotes formulas");
            Btn("Review").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Tests.Check(boxes.Keys.All(g=>g.Rule.Risk==Risk.Review),"review filter");
            Btn("Clear").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Tests.Check(!Btn("Clean").IsEnabled && result.Groups.All(g=>!g.Selected),"deselect");
            Btn("Recommend").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Tests.Check(!result.Groups.Any(g=>g.Selected && g.Rule.Risk!=Risk.Suggested),"recommend cannot select review or protected");
            Btn("Space").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Tests.Check(!Btn("Clean").IsEnabled && Btn("Clean").Visibility==Visibility.Collapsed && Rows.Children.Count>0,"analysis is read only");
            var firstDir=result.Root.Children.First();
            var firstRow=(DockPanel)((Border)Rows.Children[0]).Child;
            Tests.Check(Btn("OpenCurrent").Visibility==Visibility.Visible &&
                firstRow.Children.OfType<Button>().Any(b=>b.ToolTip!=null && b.ToolTip.ToString().EndsWith(firstDir.Path)),"space folder shortcut");
            Capture(root,@"build\Space.png",width,height);
            firstRow.Children.OfType<Button>().First(b=>Equals(b.Content,"查看")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Tests.Check(trail.Peek()==firstDir && Btn("Back").Visibility==Visibility.Visible,"drill down retained");
            Btn("Back").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            var large=new Entry { Path=@"C:\测试 文件, [1].zip",Bytes=189000000,Count=1 };
            sample.Big.Add(large);
            Btn("Large").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Tests.Check(!Btn("Clean").IsEnabled,"large files read only");
            var actions=((DockPanel)((Border)Rows.Children[0]).Child).Children.OfType<Button>().ToArray();
            Tests.Check(Btn("OpenCurrent").Visibility==Visibility.Collapsed && actions.Any(b=>Equals(b.Content,"复制路径")) &&
                actions.Any(b=>b.ToolTip!=null && b.ToolTip.ToString().EndsWith(large.Path)),"large file location and copy actions");
            Capture(root,@"build\Large.png",width,height);
            sample.Big.Remove(large);
            Btn("Suggestions").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Btn("Graphics").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Tests.Check(boxes.Count>=2 && boxes.Keys.All(g=>g.Rule.Kind=="GPU"),"NVIDIA filter");
            Search.Text="no-such-item-43c3"; Render();
            Tests.Check(Rows.Children.Count==0,"search");
            Btn("ResetSearch").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Tests.Check(Search.Text.Length==0 && Btn("ResetSearch").Visibility==Visibility.Collapsed,"reset search");
            var detail=ExpandFirst();
            var group=result.Groups.First(Include);
            var roots=detail.Children.OfType<DockPanel>().ToArray();
            Tests.Check(roots.Length==2 && group.Paths.SetEquals(roots.Select(r=>r.Children.OfType<Grid>().Single().ToolTip.ToString())),"show both package paths");
            foreach(var row in roots) CheckPathRow(row,true);
            Capture(root,@"build\Paths.png",width,height);
            CheckFilePages();
            CheckPathLayout();
            SetWorking(false); work.Done=1234567; RefreshProgress();
            Tests.Check(Text("Found").Text==work.Done.ToString("N0") && !Btn("Clean").IsEnabled,"scan count");
            Btn("Scan").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Tests.Check(work.Cancel,"stop button");
            result=null; Finish();
            Tests.Check(Get<Image>("Buddy").RenderTransform.Value.IsIdentity,"mascot motion ends");
            Window.Close();
        }
        static void CheckPathRow(DockPanel row,bool folder)
        {
            var text=row.Children.OfType<Grid>().Single().Children.OfType<TextBox>().Single();
            var button=row.Children.OfType<Button>().Single();
            Tests.Check(text.IsReadOnly && button.ToolTip.ToString().EndsWith("\n"+text.Text)
                && button.ToolTip.ToString().Contains(folder?"打开文件夹":"选中文件"),"path row action");
        }

        static void CheckPathLayout()
        {
            string path=@"C:\测试目录\"+new string('a',160)+@"\缓存 01.tmp";
            var line=PathLine(path,"#526887");
            line.Measure(new Size(245,Double.PositiveInfinity));
            line.Arrange(new Rect(0,0,245,line.DesiredSize.Height));
            line.UpdateLayout();
            var parts=line.Children.OfType<DockPanel>().Single().Children.OfType<TextBlock>().ToArray();
            Tests.Check(parts.All(t=>t.TextWrapping==TextWrapping.NoWrap && t.TextTrimming==TextTrimming.CharacterEllipsis)
                && line.ActualHeight<28 && parts.All(t=>t.ActualWidth>0),"paths stay on one line with ellipsis");
            Tests.Check(parts[0].Text==@"\缓存 01.tmp" && parts[0].ActualWidth<150,"visible file name");
            Tests.Check(line.ToolTip.ToString()==path && line.Children.OfType<TextBox>().Single().Text==path,"unabridged tooltip and copy");
            var directory=PathLine(@"C:\ProgramData\NVIDIA\grd\post-processing\1234567890abcdef1234567890abcdef","#526887",true);
            var tail=((DockPanel)directory.Children[0]).Children.OfType<TextBlock>().First();
            Tests.Check(tail.Text.StartsWith(@"\post-processing\"),"distinguish cache directories with matching IDs");
        }

        void CheckFilePages()
        {
            var files=Enumerable.Range(1,8).Select(i=>new Snapshot {
                Path=@"C:\测试 空格,文件\sample-"+i+".tmp", Size=2048
            }).ToList();
            var group=new Group { Count=files.Count, Files=files };
            var panel=(StackPanel)((Border)FilePaths(group,false)).Child;
            var header=(DockPanel)panel.Children[0];
            var rows=(StackPanel)panel.Children[1];
            var next=header.Children.OfType<Button>().First();
            var prev=header.Children.OfType<Button>().Last();
            Tests.Check(rows.Children.Count==6 && !prev.IsEnabled && next.IsEnabled,"first file page");
            next.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Tests.Check(rows.Children.Count==2 && prev.IsEnabled && !next.IsEnabled,"last file page");
            foreach(DockPanel row in rows.Children) CheckPathRow(row,false);
            prev.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Tests.Check(rows.Children.Count==6 && !prev.IsEnabled,"return to first page");
            Search.Text="sample-8";
            var filtered=(StackPanel)((Border)FilePaths(group,false)).Child;
            Tests.Check(((StackPanel)filtered.Children[1]).Children.Count==1 && group.Files.Count==8,"search keeps full cleanup group");
            ClearSearch();
        }

        public static void Preview(ScanResult sample,string image,int width,int height,bool fixture=true)
        {
            new Desktop(false).CheckView(sample,image,width,height,fixture);
        }

        [DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr param, IntPtr point);

        static void CheckAlpha(BitmapSource bitmap,int radius)
        {
            int stride=4*radius;
            byte[] pixels=new byte[stride*radius];
            foreach(int x in new[]{0,bitmap.PixelWidth-radius})
            foreach(int y in new[]{0,bitmap.PixelHeight-radius})
            {
                bitmap.CopyPixels(new Int32Rect(x,y,radius,radius),pixels,stride,0);
                int blended=0;
                for(int i=3;i<pixels.Length;i+=4)
                    if (pixels[i]>0 && pixels[i]<255) blended++;
                int outside=(x==0?0:radius-1)*4+(y==0?0:radius-1)*stride+3;
                Tests.Check(pixels[outside]==0 && blended>=radius/2,"transparent, antialiased corners");
            }
        }

        static void CheckCorners(Window target)
        {
            var surface=(Grid)target.Content;
            var backdrop=(Border)surface.Children[0];
            Tests.Check(target.AllowsTransparency && WindowChrome.GetWindowChrome(target).CornerRadius.TopLeft==0,"per-pixel alpha window");
            if (target.WindowState==WindowState.Maximized)
            {
                Tests.Check(backdrop.CornerRadius.TopLeft==0,"maximized window has square corners");
                return;
            }
            double scale=PresentationSource.FromVisual(target).CompositionTarget.TransformToDevice.M11;
            int radius=(int)Math.Round(backdrop.CornerRadius.TopLeft*scale);
            int w=(int)Math.Round(surface.ActualWidth*scale), h=(int)Math.Round(surface.ActualHeight*scale);
            var bitmap=new RenderTargetBitmap(w,h,96*scale,96*scale,PixelFormats.Pbgra32);
            bitmap.Render(surface);
            CheckAlpha(bitmap,radius);
            Console.WriteLine("{0}: antialiased {1}px corners at {2:P0}",target.Title,radius,scale);
        }

        int Hit(string name)
        {
            var item=Get<FrameworkElement>(name);
            return Hit(item.PointToScreen(new Point(item.ActualWidth/2,item.ActualHeight/2)));
        }

        int Hit(Point point)
        {
            int coord=(int)point.Y<<16 | ((int)point.X & 0xffff);
            return (int)SendMessage(new WindowInteropHelper(Window).Handle,0x84,IntPtr.Zero,new IntPtr(coord));
        }

        void CheckChrome()
        {
            Window.Width=Window.MinWidth;
            Window.Height=Window.MinHeight;
            Window.UpdateLayout();
            CheckCorners(Window);
            double right=Window.ActualWidth-14,bottom=Window.ActualHeight-14;
            Tests.Check(Hit(Window.PointToScreen(new Point(14,14)))==13 &&
                Hit(Window.PointToScreen(new Point(right,14)))==14 &&
                Hit(Window.PointToScreen(new Point(14,bottom)))==16 &&
                Hit(Window.PointToScreen(new Point(right,bottom)))==17,"diagonal resize targets");
            Tests.Check(Hit("AppIcon")==2,"draggable header");
            foreach(string name in tabs.Concat(new[]{"Scan","Export","Storage","Minimize","Maximize","CloseWindow"}))
                Tests.Check(Hit(name)==1,name+" receives pointer input");
            Window.WindowState=WindowState.Maximized;
            Window.UpdateLayout();
            CheckCorners(Window);
            Tests.Check(Btn("Maximize").ToolTip.ToString()=="还原" && Hit("CloseWindow")==1,"maximized window");
            Window.WindowState=WindowState.Normal;
            Window.UpdateLayout();
            CheckCorners(Window);
            Tests.Check(Btn("Maximize").ToolTip.ToString()=="最大化" && Hit("Scan")==1,"restore");
            Console.WriteLine("Title bar hit tests and maximize/restore passed.");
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
            screen.Window.Dispatcher.BeginInvoke(new Action(()=>{
                var dialog=screen.Window.OwnedWindows.Cast<Window>().First();
                CheckCorners(dialog);
                var heading=(DockPanel)((DockPanel)((Grid)dialog.Content).Children[1]).Children[0];
                ((Button)heading.Children[0]).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            }));
            screen.ShowDetails();
            Tests.Check(screen.Window.OwnedWindows.Count==0,"details caption close");
            screen.CheckChrome();
            screen.Btn("CloseWindow").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Tests.Check(!screen.Window.IsVisible,"custom close button");
            Tests.Seconds=screen.elapsed;
            Preview(listing,@"build\Preview.png",1024,760,false);
            Preview(listing,@"build\Compact.png",830,585,false);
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
