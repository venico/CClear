using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Security;

namespace CClear
{
    sealed class Group
    {
        public Rule Rule;
        public long Bytes;
        public int Count;
        public bool Selected;
        public List<Snapshot> Files = new List<Snapshot>();
        public HashSet<string> Paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public bool CanSelect { get { return Rule.Risk != Risk.View; } }
    }

    sealed class Entry
    {
        public string Path;
        public long Bytes;
        public int Count;
        public bool IsDirectory;
        public long SmallFiles;
        public List<Entry> Children;
        public string Name { get { return System.IO.Path.GetFileName(Path); } }
    }

    sealed class ScanResult
    {
        public Entry Root;
        public List<Group> Groups = new List<Group>();
        public List<Entry> Big = new List<Entry>();
        public int Links, Denied, Unavailable, BigCount;
        public List<string> Issues = new List<string>();
        public long Selectable { get { return Groups.Where(g=>g.CanSelect).Sum(g=>g.Bytes); } }
    }

    sealed class Work
    {
        public volatile int Done;
        public volatile string Location = "";
        public volatile bool Cancel;
        public void Check() { if (Cancel) throw new OperationCanceledException(); }
    }

    sealed class Scanner
    {
        readonly ScanResult result = new ScanResult();
        readonly Catalog catalog;
        readonly Work work;
        readonly DateTime now = DateTime.UtcNow;
        const long Threshold = 100L*1024*1024;
        readonly Dictionary<string,Group> groups = new Dictionary<string,Group>();
        public Scanner(Catalog catalog, Work work) { this.catalog=catalog; this.work=work; }

        public ScanResult Scan(string root)
        {
            result.Root = Visit(new DirectoryInfo(root), null, 0);
            catalog.LabelPackages(groups.Values);
            result.Groups = groups.Values.OrderBy(g=>g.Rule.Risk == Risk.View).ThenByDescending(g=>g.Bytes).ToList();
            result.Big = result.Big.OrderByDescending(i=>i.Bytes).Take(300).ToList();
            foreach (var g in result.Groups)
            {
                g.Selected = g.Rule.Risk == Risk.Suggested && !Cleaner.Busy(g.Rule);
                g.Files.Sort((a,b)=>b.Size.CompareTo(a.Size));
            }
            work.Check();
            return result;
        }

        static bool Unreadable(Exception e)
        {
            return e is IOException || e is UnauthorizedAccessException || e is SecurityException || e is NotSupportedException || e is ArgumentException;
        }
        void Issue(string path)
        {
            result.Denied++;
            if (result.Issues.Count < 30) result.Issues.Add(path);
        }

        Entry Visit(DirectoryInfo dir, Rule rule, int depth)
        {
            work.Check();
            var node = new Entry { Path = dir.FullName, IsDirectory=true };
            if (depth > 120) { Issue(node.Path); return node; }
            rule = catalog.At(node.Path) ?? rule;
            work.Location = node.Path;
            try
            {
                if ((dir.Attributes & FileAttributes.ReparsePoint) != 0) { result.Links++; return node; }
                foreach (var item in dir.EnumerateFileSystemInfos())
                {
                    work.Check();
                    try
                    {
                        if ((item.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Offline)) != 0)
                        { result.Links++; continue; }
                        Entry child;
                        if (item is DirectoryInfo)
                        {
                            child = Visit((DirectoryInfo)item, rule, depth+1);
                            node.Bytes += child.Bytes;
                            node.Count += child.Count;
                            if (child.Bytes == 0) continue;
                        }
                        else
                        {
                            var file = (FileInfo)item;
                            long size = file.Length;
                            node.Bytes += size;
                            node.Count++;
                            work.Done++;
                            if (rule != null && size != 0) Consider(file, rule);
                            if (size < Threshold) { node.SmallFiles+=size; continue; }
                            child = new Entry { Path=file.FullName, Bytes=size, Count=1 };
                            result.BigCount++;
                            result.Big.Add(child);
                            if (result.Big.Count == 600)
                                result.Big = result.Big.OrderByDescending(i=>i.Bytes).Take(300).ToList();
                        }
                        if (node.Children == null) node.Children = new List<Entry>();
                        node.Children.Add(child);
                    }
                    catch (Exception e) { if (!Unreadable(e)) throw; Issue(item.FullName); }
                }
            }
            catch (Exception e) { if (!Unreadable(e)) throw; Issue(node.Path); }
            if (node.Children != null) node.Children.Sort((a,b)=>b.Bytes.CompareTo(a.Bytes));
            return node;
        }

        void Consider(FileInfo file, Rule rule)
        {
            if (rule.Package != null) catalog.PackageName(rule, file.Name);
            Snapshot snap = null;
            if (rule.Risk != Risk.View)
            {
                if (!rule.Accepts(file, now)) return;
                snap = CheckedFile.Capture(file, rule);
                if (snap == null) { result.Unavailable++; return; }
            }
            Group group;
            if (!groups.TryGetValue(rule.Title, out group))
            {
                group = new Group { Rule=rule };
                groups.Add(rule.Title, group);
            }
            group.Paths.Add(rule.Root);
            group.Bytes += file.Length;
            group.Count++;
            if (snap != null) group.Files.Add(snap);
        }
    }

    sealed class Cleanup
    {
        public long Bytes;
        public int Count, Skipped, Total;
        public Dictionary<string,int> Reasons = new Dictionary<string,int>();
        public void Skip(string reason)
        {
            Skipped++;
            int count;
            Reasons.TryGetValue(reason, out count);
            Reasons[reason] = count+1;
        }
    }
    static class Cleaner
    {
        public static bool Busy(Rule rule)
        {
            foreach (var name in rule.Blockers)
            {
                try
                {
                    var processes = Process.GetProcessesByName(name);
                    foreach (var p in processes) p.Dispose();
                    if (processes.Length > 0) return true;
                }
                catch (InvalidOperationException) { return true; }
                catch (System.ComponentModel.Win32Exception) { return true; }
            }
            return false;
        }

        public static Cleanup Run(IEnumerable<Group> selected, Work work)
        {
            var answer = new Cleanup();
            foreach (Group g in selected.Where(x=>x.CanSelect && x.Selected))
            {
                work.Location = g.Rule.Title;
                answer.Total += g.Files.Count;
                bool blocked = false;
                var timer = new Stopwatch();
                foreach (var file in g.Files)
                {
                    if (work.Cancel) break;
                    if (!timer.IsRunning || timer.ElapsedMilliseconds > 1000)
                    {
                        blocked = Busy(g.Rule);
                        timer.Restart();
                    }
                    string reason;
                    try { reason = blocked ? "相关应用正在运行" : CheckedFile.Remove(file); }
                    catch (IOException) { reason = "文件不可用"; }
                    catch (UnauthorizedAccessException) { reason = "无权限"; }
                    catch (SecurityException) { reason = "系统保护"; }
                    if (reason == null) { answer.Bytes += file.Size; answer.Count++; }
                    else answer.Skip(reason);
                    work.Done++;
                }
            }
            return answer;
        }
    }
}
