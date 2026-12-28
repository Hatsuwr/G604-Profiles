using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Automation;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace G604 {
internal class Editor {
    public Window W;
    T Get<T>(string id) where T:class {return (T)W.FindName(id);}
    Button B(string id){return Get<Button>(id);}
    TextBlock T(string id){return Get<TextBlock>(id);}
    ComboBox Def,Shift;
    TextBox ProfileName;
    CheckBox Enabled;
    TextBox[] levels=new TextBox[5];
    public ImageData Live;
    readonly object receiver;
    readonly ProfileHost host;
    bool quitting,closeWhenIdle;
    ImageData pendingSave,previous;
    internal readonly DpiMonitor Sensor;
    internal Func<Window,string,BindingPicker.Assignment,byte[],BindingPicker.Assignment> ChooseBinding=BindingPicker.Edit;
    Draft draft;
    bool filling, dirty, busy,second;
    int slot=1;
    static string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"G604 Profiles","Backups");
    static string[] names={"Left click","Right click","Wheel click","G4","G5","G6","G7","G8","G9","DPI −","DPI +","Tilt left","Tilt right","Scroll down","Scroll up"};
    static string[] defaults={"80010001","80010002","80010004","90070000","80010008","80010010","80020020","8002001f","8002001e","90040000","90030000","90010000","90020000","90100000","90110000"};
    static string[] keynames={"Left click","Right click","Wheel click","G4","G5","G6","G7","G8","G9","DPI down","DPI up","Tilt left","Tilt right","Scroll down","Scroll up"};
    static byte[] Factory(int j){return j>=16?new byte[]{255,255,255,255}:Enumerable.Range(0,4).Select(i=>Convert.ToByte(defaults[j].Substring(i*2,2),16)).ToArray();}
    static TextBlock Caption(string value,double size,string color,bool bold){
        return new TextBlock{Text=value,TextTrimming=TextTrimming.CharacterEllipsis,FontSize=size,Foreground=Theme.Ink(color),FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,VerticalAlignment=VerticalAlignment.Center};
    }
    static void Name(FrameworkElement x,string s){AutomationProperties.SetName(x,s);}
    void Status(string text,bool problem=false){ T("Status").Text=text; T("Status").Foreground=Theme.Ink(problem?"#FF9898":"#B5C5D5"); }
    void Warn(string msg){Theme.Notice(W,"Check these settings",msg);}
    bool Confirm(string title,string msg){
        return Theme.Notice(W,title,msg,title.StartsWith("Discard")?"Discard edits":title.StartsWith("Write")?"Save to mouse":"Activate slot",true);
    }
    bool MayDrop(){return !dirty||Confirm("Discard unsaved edits?","Discard the unsaved edits to slot "+slot+"?");}
    public Editor(object gate=null,ProfileHost owner=null){
        receiver=gate??new object();host=owner;
        Theme.Install();
        using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))W=(Window)XamlReader.Load(s);
        T("AppVersion").Text="v"+typeof(Editor).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>().InformationalVersion;
        W.Height=Math.Min(W.Height,SystemParameters.WorkArea.Height-12);
        W.Width=Math.Min(W.Width,SystemParameters.WorkArea.Width-12);
        W.Icon=ImagingIcon();
        Theme.Chrome(W);
        Sensor=new DpiMonitor(receiver,W.Dispatcher,value=>{
            T("CurrentDpi").Text=value>0?value.ToString("N0"):"—";
        });
        Sensor.ActiveSlot=ActiveChanged;
        W.Activated+=(s,e)=>Sensor.IntervalMs=250;
        W.Deactivated+=(s,e)=>Sensor.IntervalMs=750;
        W.StateChanged+=(s,e)=>{
            if(Resident&&W.WindowState==WindowState.Minimized){
                W.Hide();
                if(!dirty&&!busy)W.Dispatcher.BeginInvoke(new Action(()=>{
                    if(!W.IsVisible&&!busy&&!dirty)W.Close();
                }));
                else if(busy)closeWhenIdle=true;
            }
            WatchDpi();
        };
        W.IsVisibleChanged+=(s,e)=>WatchDpi();
        W.Closed+=(s,e)=>Sensor.Watch(null);
        B("AppSwitch").Click+=(s,e)=>{if(host!=null)host.Settings();};
        B("Pause").Click+=(s,e)=>{if(host!=null)host.TogglePause();};
        B("Quit").Click+=(s,e)=>{if(host!=null)host.Quit();};
        foreach(int i in new[]{3,4,5,6,7,8,9,10,0,1,2,11,12,14,13})BuildInput(i);
        Def=Get<ComboBox>("Default");Shift=Get<ComboBox>("ShiftDpi");
        Enabled=Get<CheckBox>("Enabled");ProfileName=Get<TextBox>("ProfileName");
        for(int i=0;i<5;i++){
            Def.Items.Add(new ComboBoxItem());Shift.Items.Add(new ComboBoxItem());
            var box=levels[i]=new TextBox{Margin=new Thickness(0,0,6,0),MaxLength=5,Height=34,Padding=new Thickness(5,4,5,4),HorizontalContentAlignment=HorizontalAlignment.Center};
            Name(box,"DPI step "+(i+1));Get<System.Windows.Controls.Primitives.UniformGrid>("Dpis").Children.Add(box);
            box.TextChanged+=(s,e)=>{if(!filling){ UpdateDpiLabels(); Mark(); }};
        }
        Def.SelectionChanged+=(s,e)=>Mark(); Shift.SelectionChanged+=(s,e)=>Mark();
        ProfileName.TextChanged+=(s,e)=>{T("Placeholder").Visibility=ProfileName.Text.Length==0?Visibility.Visible:Visibility.Hidden; Mark();}; Enabled.Click+=(s,e)=>Mark();
        B("Refresh").Click+=(s,e)=>{if(pendingSave!=null||MayDrop())Refresh();};
        B("Activate").Click+=(s,e)=>Switch(slot);
        B("Backup").Click+=(s,e)=>Backup();
        B("Restore").Click+=(s,e)=>Restore();
        B("Save").Click+=(s,e)=>Save();
        B("Revert").Click+=(s,e)=>{if(MayDrop())ShowSlot(slot);};
        B("Copy").Click+=(s,e)=>CopyMenu();
        B("Standard").Click+=(s,e)=>{if(second){second=false;Assignments();}};
        B("Gshift").Click+=(s,e)=>{if(!second){second=true;Assignments();}};
        W.Closing+=(s,e)=>{
            if(!quitting&&Resident&&busy&&!dirty){
                e.Cancel=true;closeWhenIdle=true;W.Hide();return;
            }
            if(busy){e.Cancel=true;Status("Wait for the mouse operation to finish before closing.");}
            else if(!MayDrop())e.Cancel=true;
        };
        B("Save").IsEnabled=B("Revert").IsEnabled=false;
    }
    bool Resident{get{return host!=null&&host.Options.Enabled;}}
    internal void EndSession(){quitting=true;}
    internal void Quit(){
        if(!W.IsEnabled)return;
        if((busy||dirty)&&!W.IsVisible)host.ShowEditor();
        quitting=true;W.Close();quitting=false;
    }
    internal bool Quitting{get{return quitting;}}
    internal void Reopened(){closeWhenIdle=false;}
    internal void Problem(string message){Status(message,true);}
    internal void SwitchStatus(string state,string issue){
        var toggle=B("AppSwitch");
        toggle.Content="App switching · "+state;
        toggle.Foreground=Theme.Ink(issue!=null?"#FF9898":Resident?"#81E8D5":"#EFF4F8");
        toggle.ToolTip=issue??"Assign programs to saved onboard slots";
        B("Quit").Visibility=B("Pause").Visibility=Resident?Visibility.Visible:Visibility.Collapsed;
        B("Pause").Content=state=="Paused"?"Resume":"Pause";
    }
    static ImageSource ImagingIcon(){
        using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("App.ico")){
            if(s==null)return null;
            return new IconBitmapDecoder(s,BitmapCreateOptions.None,BitmapCacheOption.OnLoad).Frames.Last();
        }
    }
    void UpdateDpiLabels(){
        bool old=filling;filling=true;
        for(int i=0;i<levels.Length;i++){
            string t=levels[i].Text.Trim();
            var def=(ComboBoxItem)Def.Items[i];
            var shift=(ComboBoxItem)Shift.Items[i];
            def.Content=shift.Content=t.Length==0?"—":t;
            def.IsEnabled=shift.IsEnabled=t.Length!=0;
        }
        filling=old;
    }
    void Fill(){
        filling=true;
        ProfileName.Text=ImageData.Name(draft.P);Enabled.IsChecked=draft.Enabled;
        var d=ImageData.Dpis(draft.P);
        for(int i=0;i<5;i++)levels[i].Text=d[i]==0?"":d[i].ToString();
        UpdateDpiLabels(); Def.SelectedIndex=draft.P[1]; Shift.SelectedIndex=draft.P[2];
        filling=false; Assignments();
    }
    void Mark(){
        if(filling||draft==null)return;
        dirty=true; Controls();
        Status("Slot "+slot+" is a draft. Choose Review & save to write it to the mouse.");
    }

    void Controls(){
        bool idle=Live!=null&&!busy;
        B("AppSwitch").IsEnabled=!busy;
        B("Save").IsEnabled=idle&&dirty;
        B("Revert").IsEnabled=idle&&dirty;
        B("Activate").IsEnabled=idle&&!dirty&&Live.Enabled(slot)&&Live.Current!=slot;
        B("Activate").Content=Live!=null&&Live.Current==slot?"In use":"Use slot "+slot;
        foreach(string id in new[]{"Backup","Restore"}){
            B(id).IsEnabled=idle&&!dirty;
            B(id).ToolTip=dirty?"Save or revert edits first.":null;
            ToolTipService.SetShowOnDisabled(B(id),true);
        }
        B("Activate").ToolTip=dirty?"Save or revert edits first.":Live!=null&&!Live.Enabled(slot)?"Enable this slot and save it first.":"Use this slot on the mouse.";
        ToolTipService.SetShowOnDisabled(B("Activate"),true);
    }
    public void ShowSlot(int n){
        slot=n; draft=new Draft(Live,n); second=false; dirty=false;
        T("Version").Text="LIGHTSPEED    /    Firmware "+Live.Firmware+"    /    Battery "+Live.Battery+"%";
        T("SlotTitle").Text="Slot "+n;
        SlotList();
        Fill();Controls();Get<ScrollViewer>("EditorScroll").ScrollToTop();
        Status(SlotNote());
    }
    internal void ActiveChanged(int current){
        if(busy||Live==null||current<0||current>5||Live.Current==current)return;
        if(current!=0&&!Live.Enabled(current)){
            Status("The mouse has different saved slots. Refresh to review them.",true);return;
        }
        Live.Mode=current==0?2:1;Live.Current=current;
        SlotList();Controls();
        if(!dirty)Status(SlotNote());
    }
    void SlotList(){
        int n=slot;
        var list=Get<StackPanel>("Slots");list.Children.Clear();
        for(int i=1;i<=5;i++){
            bool sel=n==i;
            var btn=new Button{Padding=new Thickness(10,7,9,7),Margin=new Thickness(0,0,0,5),HorizontalContentAlignment=HorizontalAlignment.Stretch,
                Background=Theme.Ink(sel?"#173635":"#1C232C"),BorderBrush=Theme.Ink(sel?"#51C7B5":"#303B48")};
            var layout=new DockPanel();btn.Content=layout;
            var num=new Border{Height=29,Width=29,CornerRadius=new CornerRadius(6),Margin=new Thickness(0,0,10,0),Background=Theme.Ink(sel?"#64E0CA":"#293440")};
            var label=Caption(i.ToString(),14,sel?"#09241F":"#B8C8D6",true);label.HorizontalAlignment=HorizontalAlignment.Center;num.Child=label;
            layout.Children.Add(num);
            var body=new StackPanel();
            string state=Live.Current==i?"In use":Live.Enabled(i)?"Enabled":"Disabled";
            body.Children.Add(Caption(Live.Label(i),14,"#EFF4F8",true));
            var txt=Caption(state,12,Live.Enabled(i)?"#64E0CA":"#A5B3C2",false);
            body.Children.Add(txt);layout.Children.Add(body);
            Name(btn,"Slot "+i+", "+Live.Label(i)+", "+state);
            int target=i;btn.Click+=(s,e)=>{if(target!=slot&&MayDrop())ShowSlot(target);};
            list.Children.Add(btn);
        }
    }
    string SlotNote(){
        if(!Live.Enabled(slot))return "Check Enabled and save the slot to make it available.";
        if(Live.Current==slot)return "Slot "+slot+" is active on the mouse.";
        return "Editing slot "+slot+". Changes stay here until you save them.";
    }
    void Layer(string id,bool on) {
        B(id).Background=Theme.Ink(on?"#173635":"#232C36");B(id).Foreground=Theme.Ink(on?"#81E8D5":"#C2CDDA");
        B(id).BorderBrush=Theme.Ink(on?"#429D91":"#354252");
    }
    // Create the 15 controls once. Read from the current draft and layer at
    // click time so reusing a row never reuses an old slot's assignment.
    readonly Action[] paintInput=new Action[15];
    int BindingIndex(int input){return second?input+16:input;}
    static string FormatButton(byte[] b,byte[] seq){
        return seq==null ? BindingPicker.Describe(b) : Sequences.Describe(seq)??"Stored sequence";
    }
    void Assignments(){
        Layer("Standard",!second);Layer("Gshift",second);
        T("LayerHint").Text=second?"Hold a button assigned to G-Shift on the standard layer to use these controls.":"Click a thumb button or an assignment to edit it.";
        foreach(var paint in paintInput)paint();
    }
    void BuildInput(int i){
        var row=new DockPanel{Margin=new Thickness(0,3,0,3),Height=35};
        Get<StackPanel>(i>=3&&i<=10?"ButtonsLeft":"ButtonsRight").Children.Add(row);
        var label=Caption(names[i],14,"#B8C8D6",false);
        label.Width=85;row.Children.Add(label);
        var value=Caption("",13,"#EFF4F8",true);
        var btn=new Button{Content=value,Padding=new Thickness(9,4,9,4),HorizontalContentAlignment=HorizontalAlignment.Stretch};
        row.Children.Add(btn);
        btn.Click+=(s,e)=>EditInput(i);
        var map=i>=3&&i<=8?B("Map"+(i+1)):null;
        bool edited=false;
        if(map!=null){
            label.ToolTip="Thumb button "+names[i];
            map.Tag=btn;
            map.Click+=(s,e)=>EditInput(i);
            map.MouseEnter+=(s,e)=>btn.BorderBrush=Theme.Ink("#64E0CA");
            map.MouseLeave+=(s,e)=>btn.BorderBrush=Theme.Ink(edited?"#438A81":"#354252");
            btn.MouseEnter+=(s,e)=>{map.Background=Theme.Ink("#64E0CA");map.Foreground=Theme.Ink("#09241F");};
            btn.MouseLeave+=(s,e)=>{map.ClearValue(Control.BackgroundProperty);map.ClearValue(Control.ForegroundProperty);};
        }
        paintInput[i]=()=>{
            int j=BindingIndex(i);
            byte[] binding=ImageData.Button(draft.P,j),sequence;
            bool staged=draft.Extra.TryGetValue(j,out sequence);
            if(!staged)sequence=Live.Sequence(binding);
            edited=staged||!binding.SequenceEqual(ImageData.Button(Live.S[slot],j));
            string text=FormatButton(binding,sequence);
            label.Foreground=Theme.Ink(edited?"#64E0CA":"#B8C8D6");
            label.FontWeight=edited?FontWeights.SemiBold:FontWeights.Normal;
            value.Foreground=Theme.Ink(edited?"#81E8D5":"#EFF4F8");
            value.Text=text;btn.ToolTip=text;
            btn.Background=Theme.Ink(edited?"#173635":"#232C36");
            btn.BorderBrush=Theme.Ink(edited?"#438A81":"#354252");
            Name(btn,keynames[i]+", "+text);
            if(map!=null){
                map.ToolTip=names[i]+"   ·   "+text;
                Name(map,"Edit "+names[i]+", "+text);
            }
        };
    }
    void SetInput(int i,byte[] value){
        int j=BindingIndex(i);
        if(value==null||(!draft.Extra.ContainsKey(j)&&value.SequenceEqual(ImageData.Button(draft.P,j))))return;
        draft.Set(j,value);Mark();paintInput[i]();
    }
    void EditInput(int i){
        int j=BindingIndex(i);
        byte[] current=ImageData.Button(draft.P,j),saved=ImageData.Button(Live.S[slot],j),code;
        if(!draft.Extra.TryGetValue(j,out code))code=Live.Sequence(current);
        var input=new BindingPicker.Assignment(current,code){CheckSpace=draft.CheckSpace(Live,j)};
        var choice=ChooseBinding(W,keynames[i],input,Factory(j));
        if(choice==null)return;
        if(choice.Code==null){SetInput(i,choice.Binding);return;}
        var prior=Live.Sequence(saved);
        if(prior!=null&&prior.SequenceEqual(choice.Code)){SetInput(i,saved);return;}
        draft.Extra[j]=choice.Code;Mark();paintInput[i]();
    }
    static void Add(ContextMenu m,string caption,Action action){
        var it=new MenuItem{Header=caption,Padding=new Thickness(7,5,9,5)};
        it.Click+=(s,e)=>action();m.Items.Add(it);
    }
    void CopyMenu(){
        var menu=new ContextMenu();
        for(int i=1;i<=5;i++){
            if(i==slot)continue; int n=i;
            Add(menu,"Slot "+i+"    "+Live.Label(i),()=>{
                if(!MayDrop())return;
                draft=new Draft(Live,slot); draft.Import(Live,Live,n); Fill();Mark();
            });
        }
        menu.PlacementTarget=B("Copy");menu.IsOpen=true;
    }

    const string BackupFilter="G604 backup (*.g604)|*.g604";
    internal static SaveFileDialog BackupDialog(int[] slots){
        string scope=slots.Length==5?"All profiles":(slots.Length==1?"Slot ":"Slots ")+String.Join("-",slots);
        return new SaveFileDialog{
            Title="Save profile backup",Filter=BackupFilter,DefaultExt=".g604",AddExtension=true,
            InitialDirectory=folder,CheckPathExists=true,OverwritePrompt=true,RestoreDirectory=true,
            FileName="G604 - "+scope+" - "+DateTime.Now.ToString("yyyy-MM-dd HHmmss")+".g604"
        };
    }
    void Backup(){
        try {
            var picker=new ProfilePicker(W,Live,Enumerable.Range(1,5).ToArray());
            string path=null;
            picker.Review=slots=>{
                try{
                    Directory.CreateDirectory(folder);
                    var dialog=BackupDialog(slots);
                    if(dialog.ShowDialog(picker)!=true)return false;
                    path=dialog.FileName;
                    // A dotted name can look like a different extension to
                    // Windows. Confirm the final name if we have to append .g604.
                    bool append=!path.EndsWith(".g604",StringComparison.OrdinalIgnoreCase);
                    if(append)path+=".g604";
                    bool replace=File.Exists(path);
                    if(append && replace && !Theme.Notice(picker,"Replace backup?",path+" already exists.","Replace",true))
                        return false;
                    ProfileBackup.SaveAs(Live,slots,path,replace);
                    return true;
                }catch(Exception e){Theme.Notice(picker,"Could not save backup",e.Message);return false;}
            };
            if(picker.ShowDialog()!=true)return;
            string saved="Backed up "+SlotNames(picker.Selected)+".";
            Status(saved);
            Theme.Notice(W,"Backup saved",saved+"\n\n"+path);
        }catch(Exception e){Warn(e.Message);}
    }
    static string SlotNames(int[] slots){
        return slots.Length==5?"all five profiles":(slots.Length==1?"slot ":"slots ")+String.Join(", ",slots);
    }
    void Restore(){
        var dlg=new OpenFileDialog{Filter=BackupFilter,Title="Restore profiles"};
        if(Directory.Exists(folder))dlg.InitialDirectory=folder;
        if(dlg.ShowDialog(W)!=true)return;
        try {
            var backup=ProfileBackup.Load(dlg.FileName);
            ImageData.Check(Live.Unit==backup.Image.Unit && Live.Firmware==backup.Image.Firmware,
                "Choose a backup from this G604 and firmware.");
            var picker=new ProfilePicker(W,backup.Image,backup.Slots,dlg.FileName);
            ImageData before=null,plan=null;
            int[] changed=null;
            picker.Review=slots=>{
                try {
                    before=Live.Copy();
                    plan=RestorePlan.Create(before,backup,slots);
                    changed=slots.Where(n=>before.Enabled(n)!=plan.Enabled(n)||!before.S[n].SequenceEqual(plan.S[n])).ToArray();
                    if(changed.Length==0)return true;
                    foreach(int n in changed)
                        ImageData.Check(!Resident||!host.Options.Uses(n)||plan.Enabled(n),
                            "Slot "+n+" is used for app switching. Change the rule or deselect this slot before restoring it as disabled.");
                    return Theme.Notice(picker,"Restore "+SlotNames(changed)+"?",RestoreSummary(plan,changed),"Restore to mouse",true);
                }catch(Exception e){Theme.Notice(picker,"Check the selected profiles",e.Message);return false;}
            };
            if(picker.ShowDialog()!=true)return;
            if(changed.Length==0){
                Status("The selected profiles already match the mouse. Nothing was written.");return;
            }
            Run("Restoring "+SlotNames(changed)+"…",d=>d.Save(before,plan,changed,folder),slot,
                "Restored and verified "+SlotNames(changed)+".");
        }catch(Exception e){Warn(e.Message);}
    }
    public ImageData Plan(){
        var title=ProfileName.Text.Trim();
        if(title!=ImageData.Name(draft.P)){
            var encoded=new UnicodeEncoding(false,false,true).GetBytes(title);
            ImageData.Check(encoded.Length<=48,"Limit profile names to 24 characters.");
            for(int i=160;i<208;i++)draft.P[i]=title.Length==0?(byte)255:(byte)0;
            Array.Copy(encoded,0,draft.P,160,encoded.Length);
        }
        int prev=0,count=0;
        for(int i=0;i<5;i++){
            int v=0; string t=levels[i].Text.Trim();
            if(t.Length>0){
                ImageData.Check(int.TryParse(t,out v)&&v>=100&&v<=25600&&v%50==0,"Use a multiple of 50 between 100 and 25,600 for DPI step "+(i+1)+".");
                ImageData.Check(count==i && v>prev,"Enter increasing DPI steps, leaving any blanks at the end.");
                prev=v; count++;
            }
            draft.P[3+2*i]=(byte)(v&255);draft.P[4+2*i]=(byte)(v>>8);
        }
        ImageData.Check(count>0&&Def.SelectedIndex>=0&&Shift.SelectedIndex>=0&&Def.SelectedIndex<count&&Shift.SelectedIndex<count,"Select Default and DPI Shift from the populated DPI steps.");
        draft.P[1]=(byte)Def.SelectedIndex;draft.P[2]=(byte)Shift.SelectedIndex; draft.Enabled=Enabled.IsChecked==true;
        return draft.Plan(Live);
    }
    string Changes(ImageData p,int slot){
        var a=Live.S[slot];var b=p.S[slot];
        var lines=new List<string>();
        if(ImageData.Name(a)!=ImageData.Name(b))lines.Add("Name    "+Live.Label(slot)+"  →  "+p.Label(slot));
        if(Live.Enabled(slot)!=p.Enabled(slot))lines.Add(p.Enabled(slot)?"Enable slot":"Disable slot");
        if(a[0]!=1)lines.Add("Set polling to 1,000 Hz");
        if(!a.Skip(1).Take(12).SequenceEqual(b.Skip(1).Take(12))){
            int[] d=ImageData.Dpis(b);
            lines.Add("DPI    "+string.Join(" / ",d.Where(x=>x>0))+"   (default "+d[b[1]]+", shift "+d[b[2]]+")");
        }
        for(int j=0;j<32;j++){
            if(j%16==15)continue;
            var old=ImageData.Button(a,j); var next=ImageData.Button(b,j);
            if(old.SequenceEqual(next))continue;
            var oldCode=Live.Sequence(old);var newCode=p.Sequence(next);
            string before=FormatButton(old,oldCode),after=FormatButton(next,newCode);
            bool sequenceChanged=oldCode==null?newCode!=null:newCode==null||!oldCode.SequenceEqual(newCode);
            if(before!=after||sequenceChanged)lines.Add((j>=16?"G-Shift  ":"")+names[j%16]+"    "+
                (before==after?"Sequence or timing changed ("+after+")":before+"  →  "+after));
        }
        if(lines.Count==0)lines.Add("Replace slot data from the selected profile");
        return string.Join("\n",lines);
    }
    string Summary(ImageData p){
        return "Save these changes to slot "+slot+"?\n\n"+Changes(p,slot)+"\n\nThe utility will back up all slots first. Avoid other edits, check the battery and keep the receiver connected until verification finishes.";
    }
    internal string RestoreSummary(ImageData plan,int[] changed){
        var details=changed.Select(n=>"Slot "+n+"    "+plan.Label(n)+"\n"+Changes(plan,n));
        return "Only the changes below will be written. All five profiles will be backed up first. Keep the receiver connected until verification finishes.\n\n"+
            string.Join("\n\n",details);
    }
    void Save(){
        try {
            var p=Plan();
            if(p.Same(Live)){ShowSlot(slot);Status("These settings already match the mouse. Nothing was written.");return;}
            if(Resident&&host.Options.Uses(slot)&&!p.Enabled(slot)){
                Warn("Change the app switching rules before disabling slot "+slot+".");return;
            }
            if(!Confirm("Write to G604 memory",Summary(p)))return;
            pendingSave=p;previous=Live;
            Run("Backing up and saving slot "+slot+"…",d=>d.Save(Live,p,slot,folder),slot,"Saved and verified slot "+slot+". The previous settings are available under Restore profiles.");
        }catch(Exception ex){Warn(ex.Message);}
    }
    void Switch(int n){
        if(n<1||n>5)return;
        if(!Confirm("Activate slot "+n+"?","Use "+Live.Label(n)+" on the mouse? Its saved default is "+ImageData.Dpis(Live.S[n])[Live.S[n][1]].ToString("N0")+" DPI."))return;
        Run("Selecting slot "+n+"…",d=>d.Switch(Live,n),slot,"Slot "+n+" is active. You can close the editor.");
    }

    public void Display(ImageData image,int number) {
        Live=image;
        Get<Border>("Waiting").Visibility=Visibility.Collapsed;
        Get<Grid>("Main").IsEnabled=true;
        ShowSlot(number==0 ? (Live.Mode==1?Live.Current:Enumerable.Range(1,5).First(Live.Enabled)):number);
    }
    public void Refresh(){ Run("Reading your G604…",d=>d.Read(),0,null); }
    void WatchDpi(){
        Sensor.Watch(!busy&&W.IsVisible&&W.WindowState!=WindowState.Minimized?Live:null);
    }
    void Run(string title,Func<Device,ImageData> fn,int number,string done){
        if(busy)return;
        busy=true;Sensor.Watch(null);if(host!=null)host.SetEditing(true);
        B("Refresh").IsEnabled=false;Controls();
        Get<Grid>("Main").IsEnabled=false;Get<Border>("Waiting").Visibility=Visibility.Visible;
        T("WaitTitle").Text=title;T("WaitBody").Text="Keep the mouse awake and the receiver connected.";
        Get<ProgressBar>("Progress").Visibility=Visibility.Visible;
        Status("Communicating with the G604 over LIGHTSPEED…");
        var dispatcher=W.Dispatcher;
        Task.Run(()=> {
            ImageData next=null; Exception failure=null;
            try { lock(receiver)using(ReceiverLease.Enter())using(var h=Transport.Open()){next=fn(new Device(h.Request));} }
            catch(Exception e) {failure=e;}
            if(!dispatcher.HasShutdownStarted)
                dispatcher.BeginInvoke(new Action(()=>Finish(next,failure,number,done)));
        });
    }
    static bool SameStorage(ImageData a,ImageData b){
        return a.Unit==b.Unit&&a.Firmware==b.Firmware&&Enumerable.Range(0,16).All(i=>a.S[i].SequenceEqual(b.S[i]));
    }
    internal void Finish(ImageData next,Exception failure,int number,string done){
        W.Dispatcher.VerifyAccess();
        try{
            if(failure!=null)throw failure;
            if(pendingSave!=null&&number==0){
                if(SameStorage(next,pendingSave)){
                    number=slot;done="The mouse already contains the reviewed changes. Nothing was retried.";
                }else if(SameStorage(next,previous)){
                    Live=next;previous=pendingSave=null;
                    Get<Border>("Waiting").Visibility=Visibility.Collapsed;Get<Grid>("Main").IsEnabled=true;
                    SlotList();dirty=true;Status("Recovered edits to slot "+slot+". Review them before saving again.");return;
                }else if(!Theme.Notice(W,"Stored profiles have changed",
                    "The mouse differs from both the original snapshot and your edits. Discard the draft and load the current settings? Cancel keeps your draft for another refresh.",
                    "Discard and reload",true))throw new IOException("Draft retained. Reconnect the original mouse or refresh to check again.");
            }
            pendingSave=previous=null;
            busy=false;Display(next,number);Status(done??SlotNote());
        }catch(Exception ex){
            Get<Border>("Waiting").Visibility=Visibility.Visible;
            Get<Grid>("Main").IsEnabled=false;
            Get<ProgressBar>("Progress").Visibility=Visibility.Collapsed;
            T("WaitTitle").Text="Check the mouse and refresh";
            T("WaitBody").Text=ex.Message;
            T("Version").Text="LIGHTSPEED    /    Onboard memory";Status("Use Refresh to read the current settings. No action will retry automatically.",true);
            dirty=pendingSave!=null;Live=null;
            if(dirty)Status("Draft retained. Refresh to check what reached the mouse. No save will retry automatically.",true);
        }finally{
            busy=false;B("Refresh").IsEnabled=true;Controls();WatchDpi();if(host!=null)host.SetEditing(false);
            if(closeWhenIdle&&!dirty&&!W.IsVisible){closeWhenIdle=false;W.Close();}
        }
    }
    [STAThread]
    public static void Main(string[] args){
        bool startup=args.Contains("--background"),background=startup||args.Contains("--switcher");
        try{ProfileHost.Run(background,startup);}
        catch(Exception e){
            if(!background)try{Theme.Install();Theme.Notice(null,"Unable to open G604 Profiles",e.Message);}catch{System.Diagnostics.Trace.WriteLine(e.Message);}
        }
    }
}
}
