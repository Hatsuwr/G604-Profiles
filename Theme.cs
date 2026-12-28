using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;

namespace G604 {
internal static class Theme {
    static bool installed;
    public static void Install(){
        if(installed)return;
        using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("Theme.xaml")){
            Application.Current.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Load(s));
        }
        installed=true;
    }
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr window, int key, ref int value,int length);
    public static void Chrome(Window w){
        w.SourceInitialized+=delegate {
            try{
                var h=new WindowInteropHelper(w).Handle;
                int value=1;
                if(DwmSetWindowAttribute(h,20,ref value,4)!=0)DwmSetWindowAttribute(h,19,ref value,4);
                int caption=0x001f1915;
                DwmSetWindowAttribute(h,35,ref caption,4);
            }catch(DllNotFoundException){}catch(EntryPointNotFoundException){}
        };
    }
    // Only the UI thread uses this fixed palette. Frozen brushes are shared
    // across the editor and its dialogs.
    static readonly Dictionary<string,SolidColorBrush> palette=new Dictionary<string,SolidColorBrush>();
    internal static SolidColorBrush Ink(string hex){
        SolidColorBrush brush;
        if(!palette.TryGetValue(hex,out brush)){
            brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            palette.Add(hex,brush);
        }
        return brush;
    }
    public static Window NoticeWindow(Window owner,string title,string body,string action,bool question){
        var w=new Window{Width=486,SizeToContent=SizeToContent.Height,MaxHeight=Math.Min(710,SystemParameters.WorkArea.Height-32),
            ResizeMode=ResizeMode.NoResize,WindowStartupLocation=owner==null?WindowStartupLocation.CenterScreen:WindowStartupLocation.CenterOwner,
            Background=Ink("#191F27"),Foreground=Ink("#EFF4F8"),FontFamily=new FontFamily("Segoe UI"),FontSize=14,Title="G604 Profiles",ShowInTaskbar=owner==null};
        if(owner!=null)w.Owner=owner;
        Chrome(w);
        var grid=new DockPanel{Margin=new Thickness(24)};
        var head=new TextBlock{Text=title,FontWeight=FontWeights.SemiBold,FontSize=20,Margin=new Thickness(0,0,0,12),TextWrapping=TextWrapping.Wrap};
        DockPanel.SetDock(head,Dock.Top);grid.Children.Add(head);
        var bottom=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,22,0,0)};
        DockPanel.SetDock(bottom,Dock.Bottom);grid.Children.Add(bottom);
        if(question)bottom.Children.Add(new Button{Content="Cancel",IsCancel=true,IsDefault=true,Margin=new Thickness(0,0,8,0),MinWidth=92});
        var go=new Button{Content=action,MinWidth=92,Style=(Style)Application.Current.FindResource("MainButton"),IsDefault=!question};
        go.Click+=delegate {w.DialogResult=true;};
        bottom.Children.Add(go);
        grid.Children.Add(new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Content=new TextBlock{
            Text=body,TextWrapping=TextWrapping.Wrap,Foreground=Ink("#C4D1DE"),LineHeight=21}});
        w.Content=grid;
        return w;
    }
    public static bool Notice(Window owner,string title,string body,string action="OK",bool question=false){
        return NoticeWindow(owner,title,body,action,question).ShowDialog()==true;
    }
}
}
