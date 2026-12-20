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
            {"GPU","\uE7F4"},{"Browser","\uE774"},{"System","\uE770"},{"Game","\uE7FC"},{"App","\uE71D"},
            {"Dev","\uE943"},{"Folder","\uE8B7"},{"File","\uE8A5"} };
        static TextBlock Label(string value, double font, string fg, bool bold=false)
        {
            return new TextBlock { Text=value, FontSize=font, Foreground=Color(fg),
                FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
                TextTrimming=TextTrimming.CharacterEllipsis, VerticalAlignment=VerticalAlignment.Center };
        }

        static Border Symbol(string key)
        {
            bool gpu=key=="GPU";
            var icon=Label(glyphs[key],19,gpu?"#08745F":"#3368C8");
            icon.FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
            icon.HorizontalAlignment=HorizontalAlignment.Center;
            return new Border { CornerRadius=new CornerRadius(11), Background=Color(gpu?"#DFF6ED":"#ECF2FF"),
                Width=40, Height=40, Margin=new Thickness(0,0,14,0),Child=icon, VerticalAlignment=VerticalAlignment.Center };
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
                b.Foreground=Color(name==tab?"#1457CB":"#526581");
                b.BorderBrush=name==tab?Color("#225FE5"):Brushes.Transparent;
                b.FontWeight=name==tab?FontWeights.SemiBold:FontWeights.Normal;
            }
            foreach(var name in filters)
            {
                var b=Btn(name);
                bool active=name==filter;
                b.Background=Color(active?"#DEEAFE":"#F3F6FB");
                b.Foreground=Color(active?"#174FB4":"#526581");
                b.BorderBrush=Brushes.Transparent;
                b.FontWeight=active?FontWeights.SemiBold:FontWeights.Normal;
            }
            bool first=tab=="Suggestions";
            Get<StackPanel>("SelectButtons").Visibility=Get<StackPanel>("Filters").Visibility=Show(first);
            Text("ReadOnly").Visibility=Show(!first);
            Btn("Back").Visibility=Show(tab=="Space" && trail.Count>1);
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
                        var items=dir.Children.Where(x=>Matches(x.Name)).ToList();
                        foreach(var item in items.Take(150)) AddEntry(item,dir.Bytes);
                        if (items.Count>150) Text("Hint").Text+="    ·    显示前 150 项，可搜索";
                    }
                    if (dir.SmallFiles>0 && String.IsNullOrWhiteSpace(Search.Text))
                    {
                        var other=new DockPanel();
                        other.Children.Add(Symbol("File"));
                        Right(other,Amount(dir.SmallFiles));
                        other.Children.Add(Label("此目录下小于 100 MB 的文件合计",13,"#566C89"));
                        AddRow(other);
                    }
                }
            }
            Text("Hint").ToolTip=Text("Hint").Text;
            bool empty=Rows.Children.Count==0;
            Get<StackPanel>("Empty").Visibility=Show(empty);
            Text("EmptyIcon").Text="\uE721";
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
            var frame=new Border { BorderBrush=Color("#EAF0F7"),BorderThickness=new Thickness(0,0,0,1),
                Margin=new Thickness(14,0,14,0),Padding=new Thickness(3,13,3,13),Child=body };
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
            var text=Label(Size(bytes),17,"#1C365A",true);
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
                var symbol=Label("\uE72E",15,"#8193AD"); symbol.Width=35;
                symbol.FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"); top.Children.Add(symbol);
            }
            top.Children.Add(Symbol(g.Rule.Kind));
            var more=SmallButton("详情");
            more.ToolTip="查看用途、文件和完整路径";
            Right(top,more); Right(top,Amount(g.Bytes));
            var middle=new StackPanel { VerticalAlignment=VerticalAlignment.Center };
            top.Children.Add(middle);
            var line=new DockPanel();
            middle.Children.Add(line);
            var badge=Label(locked?"使用中":Level(g),11,locked || !g.CanSelect?"#53647E":
                g.Rule.Risk==Risk.Review?"#99530B":"#00735A",true);
            var tag=new Border { Child=badge,Padding=new Thickness(7,2,7,2),CornerRadius=new CornerRadius(5),
                Margin=new Thickness(0,0,10,0),Background=Color(locked || !g.CanSelect?"#EEF2F7":
                g.Rule.Risk==Risk.Review?"#FFF1D9":"#DFF6EB") };
            line.Children.Add(tag);
            var title=Label(g.Rule.Title,15,"#142947",true); title.ToolTip=g.Rule.Title; line.Children.Add(title);
            string description=locked?"退出相关软件并重新扫描后可选。"+g.Rule.Note:g.Rule.Note;
            var note=Label(g.Count.ToString("N0")+" 个文件  ·  "+description,12,"#566C89");
            note.ToolTip=description;
            note.Margin=new Thickness(0,5,0,0); middle.Children.Add(note);
            StackPanel detail=null;
            more.Click += (s,e)=>{
                if (detail==null)
                {
                    detail=new StackPanel { Margin=new Thickness(89,10,8,2) };
                    var explanation=Label(description,13,"#324D71");
                    explanation.TextWrapping=TextWrapping.Wrap;
                    detail.Children.Add(explanation);
                    foreach(var path in g.Paths) detail.Children.Add(PathText(path));
                    if (g.CanSelect && g.Files.Count>0)
                    {
                        var files=SmallButton("预览文件清单");
                        files.Margin=new Thickness(0,9,0,0); files.HorizontalAlignment=HorizontalAlignment.Left;
                        files.Click += (sender,args)=>{
                            var found=g.Files.Where(f=>Matches(f.Path)).ToList();
                            if (found.Count==0) found=g.Files;
                            string summary="共 "+found.Count.ToString("N0")+" 个，按大小列出前 200 个。勾选将处理本项全部 "+g.Count.ToString("N0")+" 个候选文件。\n\n";
                            Dialog(g.Rule.Title,summary+String.Join("\n\n",found.Take(200).Select(f=>Size(f.Size)+"    "+f.Path)),false);
                        };
                        detail.Children.Add(files);
                    }
                    panel.Children.Add(detail);
                }
                else detail.Visibility=Show(detail.Visibility!=Visibility.Visible);
                more.Content=detail.Visibility==Visibility.Visible?"收起":"详情";
            };
            AddRow(panel);
        }

        static TextBox PathText(string path)
        {
            return new TextBox { Text=path,IsReadOnly=true,BorderThickness=new Thickness(0),FontSize=12,
                Foreground=Color("#526887"),Background=Brushes.Transparent,TextWrapping=TextWrapping.Wrap,
                Margin=new Thickness(0,5,0,0),ToolTip="可选择并复制完整路径" };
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
            Right(top,action); Right(top,Amount(item.Bytes));
            var body=new StackPanel();
            var label=Label(item.Name,14,"#172D4B",true);
            label.ToolTip=item.Path;
            body.Children.Add(label);
            if (parentBytes>0)
            {
                var bar=new ProgressBar { Height=5,Foreground=Color("#5082EC"),Background=Color("#EBF1FA"),
                    BorderThickness=new Thickness(0),Maximum=100,Value=100d*item.Bytes/parentBytes,Margin=new Thickness(0,8,8,0) };
                bar.ToolTip=String.Format("{0:N0} 个文件 · 占上级 {1:0.0}%", item.Count,bar.Value);
                body.Children.Add(bar);
            }
            else
            {
                var path=Label(item.Path,12,"#5D7290"); path.ToolTip=path.Text; path.Margin=new Thickness(0,4,0,0); body.Children.Add(path);
            }
            top.Children.Add(body);
            AddRow(top);
        }
    }
}
