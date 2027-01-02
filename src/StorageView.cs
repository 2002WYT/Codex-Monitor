using System.Windows.Automation;

namespace CodexMonitor;

internal sealed class StorageView : StackPanel
{
    readonly StackPanel content = new();
    readonly TextBlock stamp = T("", 13, Muted);
    readonly string heading;
    (StorageSnapshot? Data, string Language, string Error, bool Busy)? previous;
    bool expanded = true;
    int layout;
    internal readonly Button? Reload;

    internal StorageView(string host = "", Action? refresh = null)
    {
        heading = host;
        var line = this.Add(new DockPanel().M(0,0,0,11));
        if (refresh != null)
        {
            Reload = line.Add(B("",refresh,"\uE72C",L("refreshStorage")).M(8),Dock.Right);
            Reload.Padding = new(7,5,7,5);
        }
        line.Add(stamp,Dock.Right);
        var label = line.Add(T(heading == "" ? L("storageSpace") : heading,17,Paper,true));
        if (host != "") label.ToolTip = host;
        this.Add(content);
        SizeChanged += (_,_) =>
        {
            int next = ActualWidth >= 660 ? 2 : ActualWidth >= 530 ? 1 : 0;
            if (next == layout) return;
            layout = next;
            if (previous is { } last) Display(last.Data,last.Busy,last.Error,true);
        };
    }
    internal static string Bytes(long? bytes)
    {
        if (bytes is not { } n) return "—";
        string[] units = ["B","KiB","MiB","GiB","TiB","PiB","EiB"];
        int i = 0; double x = n;
        while (x >= 1024 && i < units.Length-1) { i++; x /= 1024; }
        return x.ToString("0.##",Locale.Culture) + " " + units[i];
    }
    static string Number(long? n) => n?.ToString("N0",Locale.Culture) ?? "—";
    static string Ratio(StorageGauge g) => g.Ratio is { } ratio ?
        (ratio>0 && ratio<0.001 ? "<0.1" : (100*ratio).ToString("0.#",Locale.Culture))+"%" : "—";
    static string Hue(StorageGauge g,string normal=Mint) => g.Level switch
    {
        2 => "#FF6666", 1 => "#FFAA49", _ => normal
    };
    static string Area(string path) => path == "~" ? L("storageHome") : path;
    static string TypeName(string type) => type switch
    {
        "nfs" or "nfs4" or "xfs" or "gpfs" => type.ToUpperInvariant(),
        "lustre"=>"Lustre","virtiofs"=>"VirtioFS",_=>type
    };
    static string Remaining(StorageGauge g,bool count) => L("spaceAvailable",count ? Number(g.Remaining) : Bytes(g.Remaining));
    static string Describe(StorageGauge g, bool count)
    {
        string Format(long? n) => count ? Number(n) : Bytes(n);
        var lines = new List<string> { L("usedTotal") + "   " + Format(g.Used) + " / " + Format(g.Limit) };
        if (g.SoftFirst) lines.Add(L("softLimit",Format(g.Soft)));
        if (g.Hard>0 && g.SoftFirst) lines.Add(L("hardLimit",Format(g.Hard)));
        if (g.Remaining.HasValue) lines.Add(Remaining(g,count));
        return string.Join("\n",lines);
    }
    static Border Meter(StorageGauge g, string color, double height)
    {
        double fraction = Math.Clamp(g.Ratio ?? 0,0,1);
        var bar = new Grid();
        bar.ColumnDefinitions.Add(new() { Width=new(fraction,GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new() { Width=new(1-fraction,GridUnitType.Star) });
        if (fraction>0) bar.Add(Box(null,color,height/2));
        var track = Box(bar,Raised,height/2);
        track.Height=height;
        AutomationProperties.SetName(track,Ratio(g));
        return track;
    }
    static void Line(StackPanel body, StorageGauge g, bool files, bool prominent)
    {
        if (g.Used == null) return;
        string Format(long? n) => files ? Number(n) : Bytes(n);
        var main = body.Add(new DockPanel());
        var hue = Hue(g, files ? Blue : Mint);
        if (g.Limit != null) main.Add(T(Ratio(g),prominent?16:13,hue,true).M(10),Dock.Right);
        var label = main.Add(T("",prominent?21:14,Paper,prominent));
        var left = Format(g.Used);
        label.Inlines.Add(left);
        if (g.Limit != null)
            label.Inlines.Add(new System.Windows.Documents.Run("  /  "+Format(g.Limit)) { FontSize=prominent?15:14, Foreground=C(Muted),FontWeight=FontWeights.Normal });
        label.ToolTip = Describe(g,files);
        if (g.Limit != null)
        {
            var track=body.Add(Meter(g,hue,prominent?7:5).M(0,7,0,0));
            track.ToolTip=label.ToolTip;
        }
    }
    internal static FrameworkElement Folder() => new System.Windows.Shapes.Path
    {
        Data=Geometry.Parse("M1,4 Q1,2.5 2.5,2.5 H6 L8.5,5 H15.5 Q17,5 17,6.5 V14.5 Q17,16 15.5,16 H2.5 Q1,16 1,14.5 Z M1.5,7 H16.5"),
        Stroke=C(Blue),StrokeThickness=1.5,StrokeLineJoin=PenLineJoin.Round,
        Width=18,Height=18,VerticalAlignment=VerticalAlignment.Center
    };
    static Border Card(StorageEntry entry)
    {
        var body=new StackPanel();
        var head=body.Add(new DockPanel().M(0,0,0,8));
        var kind=entry.Volume ? TypeName(entry.Source) + " · " + L("fsCapacity") : entry.Kind=="project"?L("projectQuota"):L("personalQuota");
        var badge=head.Add(T(kind,13,Muted).M(10),Dock.Right);
        badge.ToolTip=entry.Source;
        head.Add(Folder().M(0,0,8));
        var loc=head.Add(T(Area(entry.Area),15,Paper,true));
        loc.ToolTip=entry.Volume ? entry.Mount : entry.Area;
        if (entry.Volume && !string.IsNullOrWhiteSpace(entry.Mount) && entry.Mount!=entry.Area) body.Add(T(entry.Mount,13,Muted).M(0,0,0,8));
        var g=entry.Bytes;
        if (g.Ratio != null)
        {
            Line(body,g,false,true);
            var figures=body.Add(new WrapPanel().M(0,8));
            figures.Add(T(g.SoftFirst? L("toSoft",Bytes(g.Remaining)) : Remaining(g,false),13, g.Level==0?Muted:Hue(g)).M(0,0,14));
            if (g.SoftFirst)
            {
                if (g.Hard>0) figures.Add(T(L("hardLimit",Bytes(g.Hard)),13,Muted));
            }
        }
        if (entry.Files != null)
        {
            if (g.Ratio!=null) body.Add(Box(null,BorderColor,0).M(0,11,0,8)).Height=1;
            var f=entry.Inodes;
            if (f.Ratio == null) body.Add(T("Inode   "+Number(f.Used),13,Muted));
            else
            {
                body.Add(T("Inode",13,Muted).M(0,0,0,3));
                Line(body,f,true,false);
            }
        }
        return Box(body,Design.Panel,9,15,BorderColor);
    }

    FrameworkElement MountRow(StorageEntry entry)
    {
        var box = new StackPanel();
        var top = box.Add(new DockPanel().M(0,0,0,7));
        var type=TypeName(entry.Source);
        top.Add(T(type,13,Muted).M(14),Dock.Right);
        var loc=top.Add(T(entry.Mount is null or "" ? entry.Area : entry.Mount,14,Paper,true));
        loc.ToolTip=entry.Area+"   ·   "+entry.Mount;
        var table=box.Add(new Grid());
        table.ColumnDefinitions.Add(new());
        var bytes=table.Add(new StackPanel());
        bytes.Add(T(Remaining(entry.Bytes,false),13,Muted).M(0,0,0,3));
        Line(bytes,entry.Bytes,false,false);
        if (entry.Inodes.Ratio != null)
        {
            bool sideBySide=layout==2;
            if (sideBySide) table.ColumnDefinitions.Add(new());
            else { table.RowDefinitions.Add(new()); table.RowDefinitions.Add(new()); }
            var count=table.Add(new StackPanel());
            if (sideBySide) { Grid.SetColumn(count,1); count.Margin=new(14,0,0,0); bytes.Margin=new(0,0,14,0); }
            else { Grid.SetRow(count,1); count.Margin=new(0,9,0,0); }
            count.Add(T("Inode",13,Muted).M(0,0,0,3));
            Line(count,entry.Inodes,true,false);
        }
        return box.M(0,12,0,14);
    }
    internal void Display(StorageSnapshot? snapshot, bool busy, string error = "", bool force = false)
    {
        var next=(snapshot,Locale.Code,error,busy);
        if (!force && previous == next) return;
        previous=next;
        content.Children.Clear();
        string time = snapshot?.At.LocalDateTime.ToString("HH:mm:ss") ?? "";
        stamp.Text = busy ? L("readingStorage") : error!="" && time!="" ? L("lastReading")+" · "+time : time;
        stamp.Foreground=C(error==""?Muted:Amber);
        if (error!="") content.Add(T(error,14,Amber).M(0,0,0,10)).TextWrapping=TextWrapping.Wrap;
        if (snapshot==null) return;
        var primary=snapshot.Quotas;
        var volumes=snapshot.Volumes;
        if (primary.Length==0 && volumes.FirstOrDefault(x=>x.Area=="~") is { } home)
        {
            primary=[home];
            volumes=volumes.Where(v=>v!=home).ToArray();
        }
        if (primary.Length>0)
        {
            var columns=layout==2 && primary.Length>1 ? 2 : 1;
            var cards=content.Add(new UniformGrid {Columns=columns}.M(-5,0,-5,0));
            foreach(var entry in primary) cards.Add(Card(entry).M(5,0,5,10));
        }
        if(snapshot.Delayed || snapshot.Quotas.Length==0)
        {
            var message = L(snapshot.Delayed?"quotaTimeout":"quotaUnknown");
            var hint = content.Add(T(message,13,Muted).M(0,0,0,10)); hint.TextWrapping=TextWrapping.Wrap;
        }
        if(volumes.Length==0) return;
        var label= L(volumes.Length==snapshot.Volumes.Length?"fileSystems":"otherVolumes") + "   " + volumes.Length;
        var fold=content.Add(B(label,()=>{expanded=!expanded; Display(snapshot,busy,error,true);},
            expanded ? "\uE70D" : "\uE76C",label).M(0,2,0,6));
        fold.HorizontalAlignment=HorizontalAlignment.Left; fold.Padding=new(4,5,10,5);
        if(!expanded) return;
        var mounts=new StackPanel();
        for(int i=0;i<volumes.Length;i++)
        {
            if(i>0) mounts.Add(Box(null,BorderColor,0)).Height=1;
            mounts.Add(MountRow(volumes[i]));
        }
        content.Add(Box(mounts,Design.Panel,9,0,BorderColor)).Padding=new(15,0,15,0);
    }
}
