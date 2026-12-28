using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace G604 {
// Both operations select numbered profiles. A disabled profile still has
// settings worth saving; only a missing entry in a partial file is unavailable.
internal sealed class ProfilePicker : Window {
    readonly CheckBox[] rows=new CheckBox[5];
    readonly Button toggle=new Button{FontSize=12,Padding=new Thickness(10,4,10,4)};
    readonly Button accept=new Button();
    readonly TextBlock count=Text("",13,"#B8C8D6");
    internal int[] Selected {
        get { return Enumerable.Range(1,5).Where(n=>rows[n-1].IsEnabled && rows[n-1].IsChecked==true).ToArray(); }
    }
    internal Func<int[],bool> Review;
    static TextBlock Text(string value,double size,string color){
        return new TextBlock{Text=value,FontSize=size,Foreground=Theme.Ink(color),
            VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
    }
    internal ProfilePicker(Window owner,ImageData image,int[] available,string file=null){
        bool restore=file!=null;
        if(owner!=null)Owner=owner;
        Title=restore?"Restore profiles":"Back up profiles";
        WindowStartupLocation=owner==null?WindowStartupLocation.CenterScreen:WindowStartupLocation.CenterOwner;
        Width=Math.Min(482,SystemParameters.WorkArea.Width);
        MaxHeight=SystemParameters.WorkArea.Height;
        SizeToContent=SizeToContent.Height;
        ResizeMode=ResizeMode.NoResize;
        ShowInTaskbar=false;
        FontFamily=new System.Windows.Media.FontFamily("Segoe UI");
        FontSize=14;UseLayoutRounding=true;
        Background=Theme.Ink("#101419");Foreground=Theme.Ink("#EFF4F8");
        Theme.Chrome(this);
        var body=new StackPanel{Margin=new Thickness(22,18,22,20)};
        Content=new ScrollViewer{Content=body,Background=this.Background,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        var heading=Text(Title,22,"#EFF4F8");
        heading.FontWeight=FontWeights.SemiBold;
        body.Children.Add(heading);
        if(restore){
            var source=Text(System.IO.Path.GetFileName(file),13,"#A5B3C2");
            source.Margin=new Thickness(0,4,0,0);source.ToolTip=file;
            body.Children.Add(source);
        }
        var toolbar=new DockPanel{Margin=new Thickness(0,14,0,9)};
        DockPanel.SetDock(toggle,Dock.Right);
        toolbar.Children.Add(toggle);toolbar.Children.Add(count);body.Children.Add(toolbar);
        for(int n=1;n<=5;n++){
            bool present=available.Contains(n);
            string label=present?image.Label(n):"Not in backup";
            string status=!present?"":!restore&&image.Current==n?"In use":image.Enabled(n)?"Enabled":"Disabled";
            var line=new DockPanel{Width=350,Background=System.Windows.Media.Brushes.Transparent};
            var state=Text(status,13,present&&image.Enabled(n)?"#81E8D5":"#A5B3C2");
            DockPanel.SetDock(state,Dock.Right);
            line.Children.Add(state);
            var id=Text("Slot "+n,13,"#A5B3C2");id.Width=58;
            line.Children.Add(id);
            var name=Text(label,14,"#EFF4F8");
            name.FontWeight=FontWeights.SemiBold;name.Margin=new Thickness(0,0,12,0);
            line.Children.Add(name);
            var row=rows[n-1]=new CheckBox{Content=line,IsChecked=present,IsEnabled=present,
                Margin=new Thickness(13,12,8,12),ToolTip=present?label:null};
            AutomationProperties.SetAutomationId(row,"Profile"+n);
            AutomationProperties.SetName(row,"Slot "+n+", "+label+(present?", "+status:""));
            var card=new Border{Child=row,Background=Theme.Ink("#191F27"),CornerRadius=new CornerRadius(7),
                BorderThickness=new Thickness(1),BorderBrush=Theme.Ink("#303B48"),
                Margin=new Thickness(0,0,0,6),Opacity=present?1:0.55};
            body.Children.Add(card);
            row.Checked+=delegate{Update();};row.Unchecked+=delegate{Update();};
            card.MouseLeftButtonDown+=delegate(object sender,System.Windows.Input.MouseButtonEventArgs e){
                if(row.IsEnabled && !row.IsMouseOver){row.Focus();row.IsChecked=row.IsChecked!=true;e.Handled=true;}
            };
        }
        toggle.Click+=delegate{
            bool select=rows.Any(r=>r.IsEnabled&&r.IsChecked!=true);
            foreach(var row in rows)if(row.IsEnabled)row.IsChecked=select;
        };
        var footer=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,
            Margin=new Thickness(0,14,0,0)};
        footer.Children.Add(new Button{Content="Cancel",IsCancel=true,MinWidth=88,Margin=new Thickness(0,0,9,0)});
        accept.Content=restore?"Review restore…":"Save as…";
        accept.Style=(Style)Application.Current.FindResource("MainButton");
        accept.IsDefault=true;accept.MinWidth=104;
        accept.Click+=delegate{
            var slots=Selected;
            if(slots.Length>0 && (Review==null||Review(slots)))DialogResult=true;
        };
        footer.Children.Add(accept);body.Children.Add(footer);
        Update();
    }
    void Update(){
        int selected=Selected.Length,enabled=rows.Count(r=>r.IsEnabled);
        count.Text=selected+" of "+enabled+" selected";
        toggle.Content=selected==enabled?"Clear all":"Select all";
        accept.IsEnabled=selected>0;
    }
}
}
