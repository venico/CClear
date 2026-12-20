using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Automation;
using System.IO;

namespace CClear
{
    partial class Desktop
    {
        static readonly Dictionary<string,string> glyphs = new Dictionary<string,string> {
            {"GPU","Gpu"},{"Browser","Earth"},{"System","Monitor"},{"Game","GamepadLong"},{"App","LayoutGrid"},
            {"Dev","Code"},{"Folder","Folder"},{"File","File"} };
        Geometry IconData(string name) { return (Geometry)Window.Resources["Qi"+name]; }
        ContentControl Icon(string name,double size)
        {
            return new ContentControl { Style=(Style)Window.Resources["Qi"], Content=IconData(name),
                Width=size, Height=size, Margin=new Thickness(0), HorizontalAlignment=HorizontalAlignment.Center };
        }
        static TextBlock Label(string value, double font, string fg, bool bold=false)
        {
            return new TextBlock { Text=value, FontSize=font, Foreground=Color(fg),
                FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
                TextTrimming=TextTrimming.CharacterEllipsis, VerticalAlignment=VerticalAlignment.Center };
        }

        Border Symbol(string key)
        {
            var icon=Icon(glyphs[key],22);
            icon.Foreground=Color("#406DC0");
            return new Border { CornerRadius=new CornerRadius(13), Background=Color("#EAF1FF"),
                Width=39, Height=39, Margin=new Thickness(0,0,14,0),Child=icon, VerticalAlignment=VerticalAlignment.Center };
        }

        bool Matches(string value)
        {
            return value.IndexOf(Search.Text.Trim(), StringComparison.OrdinalIgnoreCase)>=0;
        }
        bool Include(Group g)
        {
            if (filter=="Graphics" && g.Rule.Kind!="GPU") return false;
            if (filter=="Chosen" && !g.Selected) return false;
            if (filter!="All" && filter!="Graphics" && filter!="Chosen" && filter!=g.Rule.Risk.ToString()) return false;
            return Matches(g.Rule.Title) || g.Paths.Any(Matches) || g.Files.Any(f=>Matches(f.Path));
        }

        void Render()
        {
            if (work!=null) return;
            Rows.Children.Clear(); boxes.Clear();
            Get<ScrollViewer>("Scroll").ScrollToTop();
            foreach(var name in tabs)
            {
                var b=Btn(name);
                b.Foreground=Color(name==tab?"#294ADD":"#44516C");
                b.Background=name==tab?Brushes.White:Brushes.Transparent;
                b.FontWeight=name==tab?FontWeights.SemiBold:FontWeights.Normal;
            }
            foreach(var name in filters)
            {
                var b=Btn(name);
                bool active=name==filter;
                b.Background=active?Color("#26355B"):Brushes.Transparent;
                b.Foreground=active?Brushes.White:Color("#52617C");
                b.BorderBrush=Brushes.Transparent;
                b.FontWeight=active?FontWeights.SemiBold:FontWeights.Normal;
            }
            bool first=tab=="Suggestions";
            Btn("Clean").Visibility=Get<StackPanel>("Selected").Visibility=Show(first);
            Text("Prompt").Text=tab=="Space"?"搜索当前目录":"搜索名称或路径";
            Get<StackPanel>("SelectButtons").Visibility=Get<StackPanel>("Filters").Visibility=Show(first);
            Text("ReadOnly").Visibility=Show(!first);
            Btn("Back").Visibility=Show(tab=="Space" && trail.Count>1);
            Btn("OpenCurrent").Visibility=Show(tab=="Space" && result!=null);
            Get<ProgressBar>("Progress").Visibility=Visibility.Collapsed;
            Text("Hint").Text="";
            if (result!=null)
            {
                if (first)
                {
                    foreach(var group in result.Groups.Where(Include)) AddGroup(group);
                }
                else if (tab=="Large")
                {
                    Text("Hint").Text="100 MB 及以上，按大小排列  ·  仅查看";
                    foreach(var f in result.Big.Where(x=>Matches(x.Path))) AddEntry(f,0);
                }
                else
                {
                    var dir=trail.Peek();
                    Text("Hint").Text=dir.Path+"    ·    "+Size(dir.Bytes)+"    ·    子目录与大文件";
                    if (dir.Children!=null)
                    {
                        var items=dir.Children.Where(x=>Matches(x.Path)).ToList();
                        foreach(var item in items.Take(150)) AddEntry(item,dir.Bytes);
                        if (items.Count>150) Text("Hint").Text+="    ·    显示前 150 项，可搜索";
                    }
                    if (dir.SmallFiles>0 && String.IsNullOrWhiteSpace(Search.Text))
                    {
                        var other=new DockPanel();
                        other.Children.Add(Symbol("File"));
                        Right(other,ExplorerButton(dir.Path,true));
                        Right(other,Amount(dir.SmallFiles));
                        other.Children.Add(Label("此目录下小于 100 MB 的文件合计",13,"#566C89"));
                        AddRow(other);
                    }
                }
            }
            Text("Hint").ToolTip=Text("Hint").Text;
            bool empty=Rows.Children.Count==0;
            Get<StackPanel>("Empty").Visibility=Show(empty);
            Get<ContentControl>("EmptyIcon").Content=IconData("Search");
            Text("EmptyTitle").Text=result==null?"准备扫描":"没有匹配的项目";
            Text("EmptyNote").Text=result==null?"":tab=="Space"?"仅展示非空子目录和至少 100 MB 的文件":"请尝试更换分类或搜索词";
            UpdateSelected();
        }

        static void Right(DockPanel panel,UIElement item)
        {
            DockPanel.SetDock(item,Dock.Right); panel.Children.Add(item);
        }
        void AddRow(UIElement body)
        {
            var frame=new Border { BorderBrush=Color("#CFFFFFFF"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(16),
                Background=Color("#AFFFFFFF"),Margin=new Thickness(5,0,7,6),Padding=new Thickness(15,11,15,11),Child=body };
            frame.MouseEnter+=(s,e)=>frame.Background=Brushes.White;
            frame.MouseLeave+=(s,e)=>frame.Background=Color("#AFFFFFFF");
            Rows.Children.Add(frame);
        }
        static Button SmallButton(string caption)
        {
            return new Button { Content=caption,Padding=new Thickness(9,5,9,5),Foreground=Color("#235ABE"),
                Background=Color("#EFF5FF"),BorderThickness=new Thickness(0),FontSize=12,
                VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(14,0,0,0) };
        }
        static TextBlock Amount(long bytes)
        {
            var text=Label(Size(bytes),17,"#1D2847",true);
            text.FontFamily=new FontFamily("Segoe UI Semibold");
            text.Margin=new Thickness(12,0,0,0);
            return text;
        }
        void AddGroup(Group g)
        {
            var panel=new StackPanel();
            var top=new DockPanel();
            panel.Children.Add(top);
            bool locked=busy.Contains(g);
            if (g.CanSelect)
            {
                var cb=new CheckBox { IsChecked=g.Selected, IsEnabled=!locked, Width=35, VerticalAlignment=VerticalAlignment.Center };
                cb.ToolTip=locked ? "请先退出相关软件并重新扫描" : g.Rule.Title;
                AutomationProperties.SetName(cb,g.Rule.Title);
                cb.Click += (s,e)=>{ g.Selected=cb.IsChecked==true; if (filter=="Chosen") Render(); else UpdateSelected(); };
                boxes[g]=cb; top.Children.Add(cb);
            }
            else
            {
                var symbol=Icon("Lock",18);
                symbol.Foreground=Color("#8193AD");
                symbol.Margin=new Thickness(0,0,17,0); top.Children.Add(symbol);
            }
            top.Children.Add(Symbol(g.Rule.Kind));
            var more=SmallButton("");
            var arrow=Icon("ChevronDown",16);
            more.Content=arrow;
            more.Foreground=Color("#586989");
            more.Background=Brushes.Transparent;
            more.Padding=new Thickness(6,9,6,9);
            AutomationProperties.SetName(more,"详情 "+g.Rule.Title);
            more.ToolTip="查看用途、文件和完整路径";
            Right(top,more); Right(top,Amount(g.Bytes));
            var middle=new StackPanel { VerticalAlignment=VerticalAlignment.Center };
            top.Children.Add(middle);
            var line=new DockPanel { LastChildFill=false };
            middle.Children.Add(line);
            var badge=Label(locked?"使用中":Level(g),11,locked || !g.CanSelect?"#53647E":
                g.Rule.Risk==Risk.Review?"#935412":"#245BC0",true);
            var tag=new Border { Child=badge,Padding=new Thickness(7,2,7,2),CornerRadius=new CornerRadius(8),
                Margin=new Thickness(10,0,0,0),Background=Color(locked || !g.CanSelect?"#EEF2F7":
                g.Rule.Risk==Risk.Review?"#FFF3E3":"#E4EEFF") };
            var title=Label(g.Rule.Title,14,"#192546",true); title.ToolTip=g.Rule.Title; line.Children.Add(title);
            line.Children.Add(tag);
            string description=locked?"退出相关软件并重新扫描后可选。"+g.Rule.Note:g.Rule.Note;
            string brief=locked?"退出相关软件并重新扫描后可选":description;
            var note=Label(g.Count.ToString("N0")+" 个文件  ·  "+brief,12,"#62708A");
            note.ToolTip=description;
            note.Margin=new Thickness(0,4,0,0); middle.Children.Add(note);
            StackPanel detail=null;
            more.Click += (s,e)=>{
                if (detail==null)
                {
                    detail=new StackPanel { Margin=new Thickness(35,10,0,2) };
                    foreach(var path in g.Paths.OrderBy(p=>p,StringComparer.OrdinalIgnoreCase))
                        detail.Children.Add(PathRow(path,null));
                    if (g.CanSelect && g.Files.Count>0)
                        detail.Children.Add(FilePaths(g,locked));
                    panel.Children.Add(detail);
                }
                else detail.Visibility=Show(detail.Visibility!=Visibility.Visible);
                bool expanded=detail.Visibility==Visibility.Visible;
                note.TextWrapping=expanded?TextWrapping.Wrap:TextWrapping.NoWrap;
                note.Text=g.Count.ToString("N0")+" 个文件  ·  "+(expanded?description:brief);
                arrow.Content=IconData(expanded?"ChevronUp":"ChevronDown");
                more.ToolTip=expanded?"收起":"查看用途、文件和完整路径";
                if (expanded)
                    panel.BringIntoView(new Rect(0,0,1,Math.Min(235,Get<ScrollViewer>("Scroll").ViewportHeight)));
            };
            AddRow(panel);
        }

        Button ExplorerButton(string path,bool folder)
        {
            var button=SmallButton("");
            button.Content=Icon("FolderOpen",18);
            button.Width=button.Height=32;
            button.Padding=new Thickness(0);
            button.Margin=new Thickness(10,0,0,0);
            string hint=folder?"在资源管理器中打开文件夹":"在资源管理器中选中文件";
            button.ToolTip=hint+"\n"+path;
            AutomationProperties.SetName(button,hint+" "+path);
            button.Click+=(s,e)=>RevealPath(path,folder);
            return button;
        }

        static Grid PathLine(string path,string color,bool folder=false)
        {
            // Keep the file name or the last two directory names (e.g. NVIDIA cache IDs) visible.
            int split=path.LastIndexOf('\\');
            if (split<0 || split==path.Length-1) split=path.Length;
            else if (folder && split>2)
            {
                int parentStart=path.LastIndexOf('\\',split-1);
                if (parentStart>=2 && path.Length-parentStart<=52) split=parentStart;
            }
            var line=new Grid { ToolTip=path, VerticalAlignment=VerticalAlignment.Center };
            var display=new DockPanel { HorizontalAlignment=HorizontalAlignment.Left, IsHitTestVisible=false };
            var name=Label(path.Substring(split),12,color);
            var parent=Label(path.Substring(0,split),12,color);
            name.TextWrapping=parent.TextWrapping=TextWrapping.NoWrap;
            Right(display,name);
            display.Children.Add(parent);

            // Selection and copying use the original path, never the shortened display text.
            var full=new TextBox { Text=path,IsReadOnly=true,BorderThickness=new Thickness(0),FontSize=12,
                Foreground=Color(color),Background=Brushes.Transparent,TextWrapping=TextWrapping.NoWrap,
                VerticalContentAlignment=VerticalAlignment.Center,Opacity=0 };
            full.IsKeyboardFocusWithinChanged+=(s,e)=>{
                bool focused=full.IsKeyboardFocusWithin;
                display.Visibility=Show(!focused);
                full.Opacity=focused?1:0;
            };
            line.Children.Add(display);
            line.Children.Add(full);
            return line;
        }

        DockPanel PathRow(string path,long? size)
        {
            var row=new DockPanel { Margin=new Thickness(0,5,0,0) };
            Right(row,ExplorerButton(path,!size.HasValue));
            if (size.HasValue)
            {
                var amount=Label(Size(size.Value),12,"#536789",true);
                amount.Margin=new Thickness(12,0,0,0);
                Right(row,amount);
            }
            row.Children.Add(PathLine(path,size.HasValue?"#526887":"#2E4770",!size.HasValue));
            return row;
        }

        FrameworkElement FilePaths(Group group,bool locked)
        {
            const int pageSize=6;
            var files=group.Files;
            if (!String.IsNullOrWhiteSpace(Search.Text))
            {
                var matches=files.Where(f=>Matches(f.Path)).ToList();
                if (matches.Count>0) files=matches;
            }
            var body=new StackPanel();
            var header=new DockPanel();
            var rows=new StackPanel();
            var caption=Label("",12,"#395786",true);
            var previous=SmallButton("上一页");
            var next=SmallButton("下一页");
            if (files.Count>pageSize) { Right(header,next); Right(header,previous); }
            header.Children.Add(caption);
            body.Children.Add(header);
            body.Children.Add(rows);
            int start=0;
            Action renderPage=()=>{
                int end=Math.Min(start+pageSize,files.Count);
                string range=String.Format("{0} {1:N0}–{2:N0} / {3:N0}",
                    files.Count==group.Count?"文件":"匹配文件",start+1,end,files.Count);
                caption.Text=range+"    ·    "+(locked?"使用中，仅可查看":
                    "勾选将清理整项，共 "+group.Count.ToString("N0")+" 个文件");
                caption.ToolTip=caption.Text;
                previous.IsEnabled=start>0;
                next.IsEnabled=end<files.Count;
                rows.Children.Clear();
                for (int i=start;i<end;i++) rows.Children.Add(PathRow(files[i].Path,files[i].Size));
            };
            previous.Click+=(s,e)=>{ start-=pageSize; renderPage(); };
            next.Click+=(s,e)=>{ start+=pageSize; renderPage(); };
            renderPage();
            return new Border { Child=body,BorderBrush=Color("#E1EAF7"),BorderThickness=new Thickness(0,1,0,0),
                Margin=new Thickness(0,8,0,0), Padding=new Thickness(0,9,0,0) };
        }

        void AddEntry(Entry item,long parentBytes)
        {
            bool folder=item.IsDirectory;
            var top=new DockPanel();
            top.Children.Add(Symbol(folder?"Folder":"File"));
            var action=SmallButton(folder?"查看":"复制路径");
            action.Click += (s,e)=>{
                if (folder) { trail.Push(item); ClearSearch(); Render(); }
                else
                {
                    try { Clipboard.SetText(item.Path); action.Content="已复制"; }
                    catch (System.Runtime.InteropServices.COMException) { Dialog("完整路径",item.Path,false); }
                }
            };
            Right(top,ExplorerButton(item.Path,folder));
            Right(top,action); Right(top,Amount(item.Bytes));
            var body=new StackPanel();
            var label=Label(item.Name,14,"#172D4B",true);
            label.ToolTip=item.Path;
            body.Children.Add(label);
            var path=PathLine(item.Path,"#5D7290",folder);
            path.Margin=new Thickness(0,4,0,0);
            body.Children.Add(path);
            if (parentBytes>0)
            {
                var bar=new ProgressBar { Height=5,Foreground=Color("#5082EC"),Background=Color("#EBF1FA"),
                    BorderThickness=new Thickness(0),Maximum=100,Value=100d*item.Bytes/parentBytes,Margin=new Thickness(0,8,8,0) };
                bar.ToolTip=String.Format("{0:N0} 个文件 · 占上级 {1:0.0}%", item.Count,bar.Value);
                body.Children.Add(bar);
            }
            top.Children.Add(body);
            AddRow(top);
        }
    }
}
