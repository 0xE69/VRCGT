using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;
using Newtonsoft.Json.Linq;
using VRCGroupTools.Data;
using VRCGroupTools.Services;
using VRCGroupTools.Helpers;
using VRCGroupTools.ViewModels;
using static VRCGroupTools.Services.CompanionLibrary;

namespace VRCGroupTools.Views;

internal static class ServiceIndicator
{
    internal static void Watch(Window owner,TextBlock label,bool login)
    {
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMinutes(2)};
        async void Tick(object? s,EventArgs e)
        {
            var state=await CompanionStatus.ReadAsync();
            label.Text=login && state is "Operational" or "Unknown"?"Use your VRChat account to continue.":
                "VRChat · "+(login || state is "Operational" or "Unknown"?state:"Service issue");
            label.ToolTip=state+" · status.vrchat.com";
            if(state is not ("Operational" or "Unknown")) label.Foreground=Brushes.DarkOrange;
            else label.SetResourceReference(TextBlock.ForegroundProperty,"VrcMuted");
        }
        timer.Tick+=Tick;owner.Closed+=(_,_)=>timer.Stop();timer.Start();Tick(null,EventArgs.Empty);
    }
}

public sealed partial class CompanionWindow : Window
{
    readonly MainViewModel main;
    readonly IVRChatApiService api;
    VRChatApiService Social => (VRChatApiService)api;
    readonly WorkspaceDatabase store;
    readonly string ownerId;
    readonly long session;
    readonly CompanionLibrary data;
    readonly InstanceInviterService rooms=new();
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(10)};
    readonly TextBlock status=Label("Local workspace · Open Settings to enable monitoring.");
    readonly TabControl tabs=new(){Background=Brushes.Transparent,BorderThickness=new(0)};
    readonly TextBlock now=Label("No current room",16);
    bool closed,busy;
    string Key=>"companion-v1-"+ownerId;
    bool Valid()=>!closed && api.IsLoggedIn && api.CurrentUserId==ownerId && api.InvitationSession==session;
    string? lastSaved;
    void Save()
    {
        if (!Valid()) return;
        var json = JsonSerializer.Serialize(data);
        if (json == lastSaved) return;
        store.Write((Key,json));
        lastSaved = json;
    }
    public CompanionWindow(MainViewModel model,WorkspaceDatabase? workspace=null)
    {
        main=model;
        api=App.Services.GetRequiredService<IVRChatApiService>();
        store=workspace??App.Services.GetService<WorkspaceDatabase>()??WorkspaceDatabase.Current;
        ownerId=api.CurrentUserId??"";
        session=api.InvitationSession;
        if(!Valid() || Id(ownerId)!=ownerId)throw new InvalidOperationException();
        data=JsonSerializer.Deserialize<CompanionLibrary>(store.Read(Key)??"{}")??new();
        Title="VRCGT · Companion";Width=1190;Height=805;MinWidth=950;MinHeight=630;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty,"VrcCanvas");SetResourceReference(ForegroundProperty,"VrcText");
        var root=new DockPanel{Margin=new(22)};
        root.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty,"VrcText");
        Content=root;
        var header=Row(Label("Companion",24),Local((api.CurrentUserDisplayName??"Me")+" · Status",()=>tabs.SelectedIndex=2),now);
        DockTop(root,header);
        DockPanel.SetDock(status,Dock.Bottom);root.Children.Add(status);root.Children.Add(tabs);
        LibraryPage();DashboardPage();InboxPage();InstancePage();SettingsPage();TransferPage();
        FilterLibrary();DrawBoards();
        Loaded+=(_,_)=>{if(Application.Current is not App)return;timer.Tick+=Poll;timer.Start();Poll(null,EventArgs.Empty);};
        Closed+=(_,_)=>{try{Save();}catch{MessageBox.Show("Could not save recent Companion observations.");}closed=true;timer.Stop();overlay?.Close();StopVr();ClearRoomPresence();watcher?.Dispose();game?.Dispose();};
    }
    static TextBlock Label(string text,double size=13)
    {
        var t=new TextBlock{Text=text,FontSize=size,TextWrapping=TextWrapping.Wrap,Margin=new(4,6,12,6),
            FontWeight=size>=16?FontWeights.SemiBold:FontWeights.Normal,VerticalAlignment=VerticalAlignment.Center};
        t.SetResourceReference(TextBlock.ForegroundProperty,"VrcText");return t;
    }
    static TextBox Box(double width,string hint,string value="")=>new(){Width=width,ToolTip=hint,Text=value,Margin=new(3),VerticalContentAlignment=VerticalAlignment.Center};
    static CheckBox Toggle(string text,bool value)=>new(){Content=text,IsChecked=value,VerticalAlignment=VerticalAlignment.Center,Margin=new(6)};
    static ComboBox Choices(params string[] items)=>new(){ItemsSource=items,SelectedIndex=0,MinWidth=124,Margin=new(3)};
    static WrapPanel Row(params UIElement[] children){var row=new WrapPanel{Margin=new(0,2,0,4)};foreach(var c in children)row.Children.Add(c);return row;}
    static void DockTop(DockPanel p,UIElement e){DockPanel.SetDock(e,Dock.Top);p.Children.Add(e);}
    DockPanel Page(string title)
    {
        var p=new DockPanel{Margin=new(0,14,0,0)};
        tabs.Items.Add(new TabItem{Header=title,Content=p});return p;
    }
    async Task Run(Func<Task> task)
    {
        if(busy || !Valid())return;
        busy=true;
        try{await task();}
        catch(OperationCanceledException){status.Text="Cancelled.";}
        catch(InvalidOperationException ex){status.Text=ex.Message;}
        catch(Exception){status.Text="Could not complete this action. Check the connection, permissions or file format.";}
        finally{busy=false;}
    }
    Button Btn(string title,Func<Task> action,bool primary=false)
    {
        var b=new Button{Content=title,Margin=new(3)};
        if(primary)b.SetResourceReference(StyleProperty,"VrcPrimaryButton");
        b.Click+=async(_,_)=>{b.IsEnabled=false;try{await Run(action);}finally{b.IsEnabled=true;}};
        return b;
    }
    Button Local(string title,Action action)=>Btn(title,()=>{action();return Task.CompletedTask;});
    bool Confirm(string prompt)=>MessageBox.Show(this,prompt,"VRCGT Companion",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes && Valid();
    static DataGrid Table(params (string,string,int)[] cols)
    {
        var g=new DataGrid{AutoGenerateColumns=false,IsReadOnly=true,SelectionMode=DataGridSelectionMode.Single,
            HeadersVisibility=DataGridHeadersVisibility.Column,Margin=new(3),RowHeight=37,EnableRowVirtualization=true};
        g.SetResourceReference(BackgroundProperty,"VrcSurface");g.SetResourceReference(DataGrid.RowBackgroundProperty,"VrcSurface");
        g.SetResourceReference(ForegroundProperty,"VrcText");
        foreach(var (header,path,width) in cols)
            {
            var style=new Style(typeof(TextBlock));
            style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis));
            style.Setters.Add(new Setter(TextBlock.VerticalAlignmentProperty,VerticalAlignment.Center));
            style.Setters.Add(new Setter(TextBlock.ToolTipProperty,new System.Windows.Data.Binding(path)));
            style.Setters.Add(new Setter(TextBlock.MarginProperty,new Thickness(5,0,3,0)));
            g.Columns.Add(new DataGridTextColumn{Header=header,Binding=new System.Windows.Data.Binding(path),ElementStyle=style,
                MinWidth=path=="Clock"?62:path=="Kind"?76:54,Width=new DataGridLength(width,DataGridLengthUnitType.Star)});
        }
        return g;
    }
    static void Open(string uri)=>Process.Start(new ProcessStartInfo(uri){UseShellExecute=true});
    readonly DataGrid library=Table(("Type","Kind",2),("Name","Name",4),("Status","Status",2),("Favourite","Favourite",2));
    readonly TextBox search=Box(335,"Type a name or paste a VRChat ID or link");
    readonly ComboBox kind=Choices("All","Friend","User","Group","World","Avatar","Favourites");
    readonly StackPanel profile=new(){Margin=new(14,0,2,0)};
    CompanionEntry? Selected=>library.SelectedItem as CompanionEntry;
    void LibraryPage()
    {
        var page=Page("Library");
        DockTop(page,Row(Label("Find"),search,kind,Btn("Look up ID",Lookup,true),Btn("Search VRChat",RemoteSearch)));
        DockTop(page,Row(Btn("Sync friends",()=>Friends(true)),Btn("Sync groups & favourites",SyncLists),Btn("Sync my avatars",SyncAvatars)));
        var grid=new Grid();grid.ColumnDefinitions.Add(new(){Width=new(11,GridUnitType.Star)});grid.ColumnDefinitions.Add(new(){Width=new(10,GridUnitType.Star)});
        grid.Children.Add(library);var details=new ScrollViewer{Content=profile,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        Grid.SetColumn(details,1);grid.Children.Add(details);page.Children.Add(grid);
        search.TextChanged+=(_,_)=>FilterLibrary();kind.SelectionChanged+=(_,_)=>FilterLibrary();
        library.SelectionChanged+=(_,_)=>Profile();Profile();
    }
    void FilterLibrary()
    {
        var mode=kind.SelectedItem as string;
        library.ItemsSource=data.Find(search.Text).Where(x=>mode=="All" || x.Kind==mode || mode=="Favourites"&&x.Star).ToArray();
    }
    internal async void Reveal(string id)
    {
        tabs.SelectedIndex=0;kind.SelectedIndex=0;search.Text=id;
        if(data.Entries.TryGetValue(id,out var entry))library.SelectedItem=entry;
        else await Run(Lookup);
    }
    async Task SyncAvatars()
    {
        var count=0;
        for(var offset=0;offset<10000;offset+=100)
        {
            if(await Social.SocialAsync($"avatars?user=me&n=100&offset={offset}",Valid) is not JArray page)break;
            foreach(var token in page)
            {
                if((string?)token["authorId"]!=ownerId || Id((string?)token["id"]??"") is not string id || !id.StartsWith("avtr_"))continue;
                data.Put(id,(string?)token["name"]??id);count++;
            }
            if(page.Count<100)break;
        }
        Save();search.Clear();kind.SelectedItem="Avatar";FilterLibrary();status.Text=$"Synced {count} owned avatars.";
    }
    async Task RemoteSearch()
    {
        var q=search.Text.Trim();
        if(Id(q)!=null){await Lookup();return;}
        if(q.Length<3 || q.Length>100)throw new InvalidOperationException("Enter 3–100 characters or paste a VRChat ID.");
        var mode=kind.SelectedItem as string;
        if(mode=="Avatar"){await SyncAvatars();search.Text=q;return;}
        if(mode is "Friend" or "Favourites"){FilterLibrary();return;}
        var routes=new[]{("User","users?search="),("World","worlds?search="),("Group","groups?query=")};
        var found=new List<CompanionEntry>();
        foreach(var (type,route) in routes.Where(t=>mode=="All" || t.Item1==mode))
        {
            if(await Social.SocialAsync(route+Uri.EscapeDataString(q)+"&n=20",Valid) is not JArray list)continue;
            foreach(var x in list)
            {
                if(Id((string?)x["id"]??"") is not string id)continue;
                found.Add(new(){Id=id,Name=(string?)x["displayName"]??(string?)x["name"]??id});
            }
        }
        if(found.Count==0){status.Text="No results returned. Use an exact ID or sync owned avatars.";return;}
        var matches=Table(("Type","Kind",2),("Name","Name",4),("ID","Id",6));matches.ItemsSource=found;
        var add=new Button{Content="Save selected to library",Margin=new(6)};
        var panel=new DockPanel{Margin=new(16)};DockPanel.SetDock(add,Dock.Bottom);panel.Children.Add(add);panel.Children.Add(matches);
        var dialog=new Window{Title="VRChat search · "+q,Content=panel,Background=Background,Foreground=Foreground,Owner=this,
            Width=830,Height=540,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        add.Click+=(_,_)=>{if(matches.SelectedItem!=null)dialog.DialogResult=true;};
        if(dialog.ShowDialog()==true && Valid() && matches.SelectedItem is CompanionEntry choice)
        {data.Put(choice.Id,choice.Name);Save();Reveal(choice.Id);}
    }
    async Task Lookup()
    {
        var id=Id(search.Text)??throw new InvalidOperationException("Paste a user, group, avatar or world ID or URL. Name search uses your local library.");
        var obj=await Social.SocialAsync(PathFor(id),Valid);
        if((string?)obj["id"]!=id)throw new InvalidOperationException("No exact match.");
        var entry=data.Put(id,(string?)obj["displayName"]??(string?)obj["name"]??id);
        Save();kind.SelectedIndex=0;search.Text=id;FilterLibrary();library.SelectedItem=entry;status.Text="Added to this account’s local library.";
    }
    async Task Friends(bool all)
    {
        status.Text="Reading friends…";
        var list=await Social.CompanionFriendsAsync(Valid,all);
        var at=DateTimeOffset.UtcNow;
        var found=new HashSet<string>();
        foreach(var (person,online) in list) if(found.Add(person.Id))data.Observe(person,at,online);
        foreach(var old in data.Entries.Values.Where(x=>x.Friend&&!found.Contains(x.Id) && (all || x.Status!="offline")))
        {
            if(all && found.Count>0){old.Friend=false;data.Log("Friend",old.Name,"No longer on the returned list");}
            if(old.Status!="Not observed" && !all)data.Log("Presence",old.Name,"No longer observed online");
            old.Status="Not observed";old.Location=old.Avatar="";
        }
        Save();if(all)FilterLibrary();else library.Items.Refresh();
        RefreshFeed();
        status.Text=$"{found.Count} friends returned · {at.LocalDateTime:t}";
    }
    async Task SyncLists()
    {
        var count=0;
        foreach(var route in new[]{"users/"+ownerId+"/groups","favorites"})
        for(int offset=0;offset<10000;offset+=100)
        {
            var response=await Social.SocialAsync(route+(route=="favorites"?$"?n=100&offset={offset}":""),Valid);
            if(response is not JArray page) break;
            foreach(var x in page)
            {
                var id=Id((string?)x["favoriteId"]??(string?)x["groupId"]??(string?)x["id"]??"");
                if(id==null)continue;
                var item=data.Entries.GetValueOrDefault(id)??data.Put(id,(string?)x["name"]??(string?)x["group"]?["name"]??id);
                if(route=="favorites")item.Star=true;
                count++;
            }
            if(route!="favorites" || page.Count<100)break;
        }
        Save();FilterLibrary();status.Text=$"Read {count} memberships and favourites. Look up an ID to refresh its name.";
    }
    void Profile()
    {
        profile.Children.Clear();
        void Add(UIElement e)=>profile.Children.Add(e);
        if(Selected is not {} x)
        {
            Add(Label("Your library",19));Add(Label("Sync friends or favourites, or paste a VRChat link to add an item. Select a row to see activity and notes."));return;
        }
        Add(Label(x.Name,20));
        Add(Label(x.Id));
        Add(Row(Local(x.Star?"Unstar":"Favourite",()=>{x.Star=!x.Star;Save();FilterLibrary();library.SelectedItem=x;}),
            Local("Open profile",()=>Open("https://vrchat.com/home/"+PathFor(x.Id).Replace("users/","user/").Replace("avatars/","avatar/").Replace("worlds/","world/").Replace("groups/","group/"))),
            Local("Remove locally",()=>{if(Confirm("Remove this library item, notes and its activity samples?")){data.Entries.Remove(x.Id);Save();FilterLibrary();}})));
        if(x.Id.StartsWith("usr_"))
        {
            Add(Label($"{x.Status}  {x.Location}\n{x.Avatar}\nFirst seen {x.First.LocalDateTime:d}   ·   Together {x.Together/60} min\nAdded {(!string.IsNullOrWhiteSpace(x.Since)?x.Since:"date unavailable")}   ·   Last online sample {x.Seen?.LocalDateTime.ToString("g")??"—"}"));
            if(x.Names.Count>0)Add(Label("Previous names · "+string.Join(", ",x.Names)));
            Add(Row(Btn(x.Friend?"Unfriend":"Send friend request",async()=>{
                var remove=x.Friend;
                if(!Confirm($"{(remove?"Unfriend":"Send a friend request to")} {x.Name} ({x.Id})?"))return;
                await Social.SocialAsync(remove?"auth/user/friends/"+x.Id:"user/"+x.Id+"/friendRequest",Valid,remove?HttpMethod.Delete:HttpMethod.Post);
                if(remove)x.Friend=false;
                Save();FilterLibrary();status.Text="Request accepted by VRChat.";
            }),Btn("Invite to room",async()=>{
                var room=rooms.GetCurrentInstance();
                if(room==null)throw new InvalidOperationException("No active VRChat room detected.");
                if(!Confirm($"Invite {x.Name} ({x.Id}) to {room.WorldId}?"))return;
                var sent=await api.InviteUserToInstanceGuardedAsync(x.Id,room.WorldId,room.InstanceId,()=>Valid()&&rooms.GetCurrentInstance()?.SessionKey==room.SessionKey);
                status.Text=sent?"Invitation sent.":"Invitation not confirmed.";
            })));
            Add(Label("Activity by local hour",16));
            var cells=x.Activity??new int[168];var peak=cells.Max();
            var map=new UniformGrid{Columns=25,Rows=8,Height=138};
            var days=new[]{"Mo","Tu","We","Th","Fr","Sa","Su"};
            for(int i=-1;i<24;i++)map.Children.Add(new TextBlock{Text=i>=0&&i%3==0?i.ToString():"",FontSize=10});
            for(int i=0;i<168;i++)
            {
                if(i%24==0)map.Children.Add(new TextBlock{Text=days[i/24],FontSize=10});
                map.Children.Add(new Border{Background=new SolidColorBrush(Color.FromRgb(74,168,210)),Opacity=cells[i]==0?.12:.3+.7*cells[i]/peak,
                    CornerRadius=new(2),Margin=new(1),ToolTip=$"{days[i/24]} {i%24:00}:00 · {cells[i]} online samples"});
            }
            Add(map);
            Add(Label($"{cells.Sum(n => (long)n):N0} online samples · {cells.Count(n=>n>0)} of 168 weekly hours observed"));
            Add(Local("Clear observations", () => {
                if (!Confirm($"Clear {x.Name}’s activity samples, previous names, presence and time together? Notes, shared feed and local logs stay. New observations may accumulate.")) return;
                data.ClearObservations(x.Id);
                Save();
                Profile();
            }));
            var ix=Array.IndexOf(cells,peak);
            Add(Label(peak==0?"No online samples. Enable monitoring in Settings.":$"Peak · {days[ix/24]} {ix%24:00}:00 · {peak} observations"));
        }
        if(x.Kind is "World" or "Avatar")Add(Btn("Edit creator details",()=>EditCreation(x)));
        var discord=Box(210,"Discord name",x.Discord);discord.MaxLength=128;
        if(x.Id.StartsWith("usr_"))Add(Row(Label("Discord"),discord));
        var note=Box(double.NaN,"Local memo",x.Note);note.Height=78;note.MaxLength=4000;note.AcceptsReturn=true;note.TextWrapping=TextWrapping.Wrap;
        Add(Label("Private notes",16));Add(note);
        Add(Local("Save notes",()=>{x.Note=note.Text;x.Discord=discord.Text;Save();status.Text="Saved in the active workspace.";}));
    }

    readonly ComboBox boardList=new(){MinWidth=155,DisplayMemberPath="Name",Margin=new(3)};
    readonly ComboBox layout=Choices("Three columns","Feed above","Instance above","Feed only","Game log only","Instance only");
    readonly TextBox boardName=Box(144,"Dashboard name"),filter=Box(183,"Comma-separated event types or names");
    readonly CheckBox times=Toggle("Time",true),details=Toggle("Details",true);
    readonly Grid widgets=new();
    readonly DataGrid feed=EventsTable(),gameLog=EventsTable(),occupants=Table(("Player","DisplayName",2),("Joined","JoinTime",2));
    static DataGrid EventsTable()=>Table(("Time","Clock",2),("Event","Kind",2),("Name","Name",3),("Details","Detail",4));
    void DashboardPage()
    {
        var p=Page("Dashboards");
        DockTop(p,Row(boardList,boardName,layout,Local("Save layout",()=>{
            var name=boardName.Text.Trim();if(name.Length==0)return;
            data.Boards.RemoveAll(b=>b.Name==name);data.Boards.Add(new(name,layout.Text,filter.Text,times.IsChecked==true,details.IsChecked==true));
            Save();DrawBoards(data.Boards.Count-1);
        }),Local("Delete",()=>{if(data.Boards.Count>1 && boardList.SelectedItem is CompanionBoard b && Confirm("Delete "+b.Name+"?")){data.Boards.Remove(b);Save();DrawBoards();}})));
        DockTop(p,Row(Label("Filter events"),filter,times,details,Local("Pop out feed",ShowOverlay)));
        p.Children.Add(widgets);
        boardList.SelectionChanged+=(_,_)=>{
            if(boardList.SelectedItem is not CompanionBoard b)return;
            boardName.Text=b.Name;layout.SelectedItem=b.Layout;filter.Text=b.Filter;times.IsChecked=b.ShowTime;details.IsChecked=b.ShowDetail;RenderBoard();
        };
        layout.SelectionChanged+=(_,_)=>RenderBoard();filter.TextChanged+=(_,_)=>RefreshFeed();
        times.Click+=(_,_)=>RefreshFeed();details.Click+=(_,_)=>RefreshFeed();
    }
    void DrawBoards(int index=0){boardList.ItemsSource=data.Boards.ToList();boardList.SelectedIndex=index;}
    static bool Match(CompanionEvent e,string keywords)=>string.IsNullOrWhiteSpace(keywords) ||
        keywords.Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries).Any(k=>(e.Kind+" "+e.Name+" "+e.Detail).Contains(k,StringComparison.OrdinalIgnoreCase));
    void RefreshFeed()
    {
        var items=data.Events.Where(e=>Match(e,filter.Text)).ToList();
        feed.ItemsSource=items;gameLog.ItemsSource=items.Where(e=>e.Kind is "Room" or "Join" or "Leave" or "Video");
        foreach(var table in new[]{feed,gameLog})
        {
            table.Columns[0].Visibility=times.IsChecked==true?Visibility.Visible:Visibility.Collapsed;
            table.Columns[3].Visibility=details.IsChecked==true?Visibility.Visible:Visibility.Collapsed;
        }
        occupants.Columns[1].Visibility=times.IsChecked==true?Visibility.Visible:Visibility.Collapsed;
        if(headset!=null)
        {
            try{headset.Update(data.Events.Where(e=>Match(e,data.OverlayFilter)));}
            catch{StopVr();status.Text="Headset feed disconnected.";}
        }
        if(overlay!=null)overlayFeed.ItemsSource=data.Events.Where(e=>Match(e,data.OverlayFilter)).Take(80);
    }
    void RenderBoard()
    {
        foreach(DockPanel old in widgets.Children)old.Children.Clear();
        widgets.Children.Clear();widgets.RowDefinitions.Clear();widgets.ColumnDefinitions.Clear();
        var mode=layout.SelectedIndex;
        var list=new[]{("Feed",feed),("Game log",gameLog),("Instance",occupants)};
        if(mode>=3)list=[list[mode-3]];
        if(mode==2)(list[0],list[2])=(list[2],list[0]);
        bool split=mode is 1 or 2;
        for(int i=0;i<(split?2:list.Length);i++)widgets.ColumnDefinitions.Add(new());
        if(split){widgets.RowDefinitions.Add(new());widgets.RowDefinitions.Add(new());}
        for(int i=0;i<list.Length;i++)
        {
            var card=new DockPanel{Margin=new(4)};DockTop(card,Label(list[i].Item1,17));card.Children.Add(list[i].Item2);
            Grid.SetColumn(card,split?Math.Max(0,i-1):i);if(split){Grid.SetRow(card,i==0?0:1);if(i==0)Grid.SetColumnSpan(card,2);}
            widgets.Children.Add(card);
        }
        RefreshFeed();
    }

    public record NoticeRow(string Id,string Type,string Sender,string Message,string Location);
    readonly DataGrid inbox=Table(("Type","Type",2),("From","Sender",2),("Message","Message",4),("Instance","Location",4));
    readonly ComboBox presets=new(){MinWidth=220,Margin=new(3)};
    readonly TextBlock inboxHealth = Label("Inbox has not been checked this session.");
    readonly TextBlock sharing = Label("No public room shared.");
    readonly TextBlock lastAction = Label("No device or creator actions this session.");
    void RecordAction(string action) => lastAction.Text = $"Last success · {action} · {DateTime.Now:G}";
    void InboxPage()
    {
        var p=Page("Inbox");
        DockTop(p, inboxHealth);
        DockTop(p,Row(Btn("Refresh",Notifications,true),Btn("Accept friend",async()=>{
            if(inbox.SelectedItem is not NoticeRow n || n.Type!="friendRequest" || !Regex.IsMatch(n.Id,@"^(?:not|frq)_[a-f0-9-]{36}$"))
                throw new InvalidOperationException("Select a friend request.");
            if(!Confirm("Accept friend request from "+n.Sender+"?"))return;
            await Social.SocialAsync("auth/user/notifications/"+n.Id+"/accept",Valid,HttpMethod.Put);
            await Notifications();
        }),Local("Join invite",()=>{
            if(inbox.SelectedItem is not NoticeRow n || n.Type!="invite" || !Regex.IsMatch(n.Location,@"^wrld_[a-f0-9-]{36}:[a-zA-Z0-9_~()-]+$"))
                throw new InvalidOperationException("Select an invitation with a room address.");
            if(Confirm($"Join {n.Sender}'s invitation?\n{n.Location}"))Open("vrchat://launch?id="+n.Location);
        }),Btn("Dismiss",async()=>{
            if(inbox.SelectedItem is not NoticeRow n || !Regex.IsMatch(n.Id,@"^(?:not|frq)_[a-f0-9-]{36}$"))return;
            if(!Confirm($"Dismiss this {n.Type} from {n.Sender} on VRChat?"))return;
            await Social.SocialAsync("auth/user/notifications/"+n.Id+"/hide",Valid,HttpMethod.Put);
            await Notifications();
        }),Local("View on VRChat",()=>Open("https://vrchat.com/home"))));
        var bottom=new StackPanel{Margin=new(0,6,0,8)};
        var choice=Choices("active","join me","ask me","busy");
        var description=Box(224,"Status description");description.MaxLength=32;
        void Reload(){presets.ItemsSource=data.Presets.ToList();presets.SelectedIndex=0;}
        Reload();
        bottom.Children.Add(Label("Social status presets",17));
        bottom.Children.Add(Row(choice,description,Local("Save preset",()=>{
            var item=new SocialPreset(choice.Text,description.Text.Trim());
            if(!data.Presets.Contains(item))data.Presets.Insert(0,item);Save();Reload();
        })));
        presets.Margin=new(3,10,3,3);
        bottom.Children.Add(Row(presets,Btn("Apply status",async()=>{
            if(presets.SelectedItem is not SocialPreset s || !Confirm($"Set your status to {s.Status} · {s.Message}?"))return;
            await Social.SocialAsync("users/"+ownerId,Valid,HttpMethod.Put,new{status=s.Status,statusDescription=s.Message});
            status.Text="Updated your VRChat status.";
        },true),Local("Remove",()=>{if(presets.SelectedItem is SocialPreset s){data.Presets.Remove(s);Save();Reload();}})));
        DockPanel.SetDock(bottom,Dock.Bottom);p.Children.Add(bottom);p.Children.Add(inbox);
    }
    readonly HashSet<string> seenNotifications=[];
    async Task Notifications()
    {
        try
        {
            await ReadInbox();
            inboxHealth.Text = $"Last successful inbox check · {DateTime.Now:G}";
        }
        catch { inboxHealth.Text = $"Inbox unavailable · {DateTime.Now:T} · Previous results may be stale"; throw; }
    }
    async Task ReadInbox()
    {
        if(await Social.SocialAsync("auth/user/notifications?n=100",Valid) is not JArray items)return;
        var selected=(inbox.SelectedItem as NoticeRow)?.Id;
        var result=new List<NoticeRow>();
        foreach(var token in items)
        {
            var obj=token["details"] as JObject;
            if(obj==null && token["details"]?.Type==JTokenType.String)
                try{obj=JObject.Parse(token["details"]!.ToString());}catch(Newtonsoft.Json.JsonException){}
            var row=new NoticeRow((string?)token["id"]??"",(string?)token["type"]??"",(string?)token["senderUsername"]??"VRChat",
                (string?)token["message"]??"",(string?)obj?["worldId"]??"");
            result.Add(row);
            if(seenNotifications.Add(row.Id))data.Log("Inbox",row.Sender,row.Type);
        }
        inbox.ItemsSource=result;
        inbox.SelectedItem=result.FirstOrDefault(x=>x.Id==selected);
        RefreshFeed();Save();status.Text=$"{result.Count} notifications · {DateTime.Now:t}";
    }
    readonly DataGrid players=Table(("Player","DisplayName",3),("User ID","UserId",6),("Joined","JoinTime",3));
    readonly ListBox videos=new(){Height=105,Margin=new(4)};
    readonly TextBlock roomSummary=Label("Waiting for a completed room join…",16);
    void InstancePage()
    {
        var p=Page("Live room");
        DockTop(p,roomSummary);
        var links=new StackPanel();
        links.Children.Add(Row(Label("Logged video links",16),Local("Copy selected link",()=>{
            if(videos.SelectedItem is string url)Clipboard.SetText(url);
        }),Local("Tag a photo",()=>TagOne())));
        links.Children.Add(videos);DockPanel.SetDock(links,Dock.Bottom);p.Children.Add(links);p.Children.Add(players);
    }
    CompanionOverlay? headset;
    void StopVr()
    {
        var active=headset;headset=null;
        try{active?.Dispose();}catch{status.Text="SteamVR disconnected.";}
    }
    void ToggleVr()
    {
        if(headset!=null){StopVr();status.Text="Headset feed stopped.";return;}
        try
        {
            headset=new();
            headset.Start();
            headset.Update(data.Events.Where(e=>Match(e,data.OverlayFilter)));
            RecordAction("Headset feed started");
            status.Text="Headset feed active. Use the same button to turn it off.";
        }
        catch {StopVr();status.Text="Could not open the overlay. Connect a headset and start SteamVR.";}
    }
    void Notices()
    {
        using var stream=typeof(CompanionWindow).Assembly.GetManifestResourceStream("VRCGroupTools.OpenVR-Notices.txt")!;
        using var reader=new StreamReader(stream);
        var box=Box(double.NaN,"Licences",reader.ReadToEnd());
        box.IsReadOnly=true;box.TextWrapping=TextWrapping.Wrap;box.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
        new Window{Title="OpenVR licences",Owner=this,Content=box,Width=710,Height=520,WindowStartupLocation=WindowStartupLocation.CenterOwner}.ShowDialog();
    }
    Window? overlay;
    readonly DataGrid overlayFeed=EventsTable();
    void ShowOverlay()
    {
        if(overlay!=null){overlay.Activate();return;}
        var panel=new DockPanel{Margin=new(8)};
        var terms=Box(192,"Filter by event or name",data.OverlayFilter);
        DockTop(panel,Row(Label("Live feed",16),terms,Local("Apply",()=>{data.OverlayFilter=terms.Text;Save();RefreshFeed();})));
        panel.Children.Add(overlayFeed);
        overlay=new Window{Title="VRCGT · Live feed",Width=640,Height=360,Content=panel,Owner=this,Topmost=true,Background=Background,Foreground=Foreground};
        overlay.Closed+=(_,_)=>{panel.Children.Clear();overlay=null;};
        overlay.Show();RefreshFeed();
    }
    readonly ListBox apps=new(){Height=95,Margin=new(4)};
    void SettingsPage()
    {
        var page=Page("Settings");var stack=new StackPanel();
        page.Children.Add(new ScrollViewer{Content=stack,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        void Option(string label,bool value,Action<bool> change)
        {
            var box=Toggle(label,value);
            box.Click+=(_,_)=>{if(!Valid())return;change(box.IsChecked==true);try{Save();}catch{status.Text="Could not save this preference.";}};
            stack.Children.Add(box);
        }
        stack.Children.Add(Label("While Companion is open",18));
        stack.Children.Add(Label("Room observations and local notes stay in this account’s SQLite workspace. Online samples are observations, not continuous play time."));
        Option("Refresh inbox every minute and online friends every two minutes",data.Monitor,v=>data.Monitor=v);
        Option("Show public rooms in Discord when Rich Presence is enabled",data.Presence,v=>{data.Presence=v;if(!v)ClearRoomPresence();});
        stack.Children.Add(sharing);
        stack.Children.Add(lastAction);
        stack.Children.Add(Label("Device checks · Start SteamVR and verify the feed in your headset. Open a public room to check player count and media. Take a PNG and check the VRCGT subfolder for a tagged copy."));
        stack.Children.Add(Row(Local("Pop out live feed",ShowOverlay),Local("Toggle SteamVR feed",ToggleVr),Local("OpenVR licences",Notices),Label("Set event filters in the pop-out.")));
        stack.Children.Add(Label("Photo library",18));
        var folder=Label(data.PhotoFolder==""?"No folder selected":data.PhotoFolder);
        stack.Children.Add(Row(Local("Choose folder",()=>{
            var picker=new OpenFolderDialog();
            if(picker.ShowDialog(this)!=true)return;
            data.PhotoFolder=picker.FolderName;folder.Text=data.PhotoFolder;data.TagPhotos=true;Save();WatchPhotos();
        }),Local("Stop watching",()=>{data.TagPhotos=false;Save();WatchPhotos();folder.Text="Stopped";}),folder));
        stack.Children.Add(Label("New PNG photos get a separate copy in VRCGT with the world name and ID embedded. Originals stay untouched."));
        stack.Children.Add(Label("Game startup and recovery",18));
        Option("Launch selected desktop apps on a new VRChat start",data.Launch,v=>data.Launch=v);
        Option("After an abnormal exit, restart into the last confirmed public room once",data.Restart,v=>data.Restart=v);
        void ListApps()=>apps.ItemsSource=data.Apps.ToArray();
        if(data.Apps.Count>0 && !CompanionLocal.Approved(data.Apps,ownerId,data.LaunchApproval))
        {data.Apps.Clear();data.Launch=false;status.Text="Re-add desktop apps to approve them on this Windows login.";}
        ListApps();stack.Children.Add(apps);
        stack.Children.Add(Row(Local("Add local app",()=>{
            var pick=new OpenFileDialog{Filter="Windows application|*.exe"};
            if(pick.ShowDialog(this)==true && CompanionLocal.LocalExe(pick.FileName) && !data.Apps.Contains(pick.FileName) &&
                Confirm("Allow this program to start with VRChat?\n"+pick.FileName))
            {data.Apps.Add(pick.FileName);data.LaunchApproval=CompanionLocal.Approval(data.Apps,ownerId);Save();ListApps();}
        }),Local("Remove selected",()=>{if(apps.SelectedItem is string path){data.Apps.Remove(path);data.LaunchApproval=CompanionLocal.Approval(data.Apps,ownerId);Save();ListApps();}})));
    }

    readonly DataGrid bans=Table(("User ID","Id",5),("Resolved name","Name",3),("Review","Status",4));
    readonly List<CompanionEntry> review=[];
    string reviewGroup="";
    void TransferPage()
    {
        var p=Page("Transfer");
        DockTop(p,Label("Library transfer",18));
        DockTop(p,Label("JSON includes local friends, Discord names, avatars, worlds, favourites and notes. Treat it as private. Imports fill empty fields and never send friend requests."));
        DockTop(p,Row(Local("Export library",()=>{
            var dialog=new SaveFileDialog{Filter="JSON|*.json",FileName="VRCGT-library.json"};
            if(dialog.ShowDialog(this)==true)File.WriteAllText(dialog.FileName,JsonSerializer.Serialize(data.Export(),new JsonSerializerOptions{WriteIndented=true}));
        }),Local("Import library",()=>{
            var pick=new OpenFileDialog{Filter="Library JSON|*.json"};
            if(pick.ShowDialog(this)!=true || new FileInfo(pick.FileName).Length>16000000)return;
            var list=JsonSerializer.Deserialize<List<CompanionExport>>(File.ReadAllText(pick.FileName))??[];
            var preview = CompanionLibrary.ReviewImport(list);
            var invalid = string.Join(", ", preview.Rejected.Take(12));
            status.Text = $"{preview.Valid.Count} valid · {preview.Rejected.Count} rejected or duplicate rows" +
                (invalid == "" ? "" : $" · First rejected rows {invalid}");
            if(preview.Valid.Count == 0 || !Confirm(status.Text + "\nMerge valid entries? Existing notes are preserved.")) return;
            var count=data.Import(preview.Valid);Save();FilterLibrary();status.Text=$"Merged {count} valid records.";
        })));
        DockTop(p,Row(Local("Import favourite groups",()=>{
            var pick=new OpenFileDialog{Filter="Group IDs or URLs|*.txt;*.csv"};
            if(pick.ShowDialog(this)!=true || new FileInfo(pick.FileName).Length>4000000)return;
            var lines=File.ReadAllLines(pick.FileName);
            var groups=lines.Select(Id).OfType<string>().Where(id=>id.StartsWith("grp_")).Distinct().ToList();
            if(!Confirm($"Star {groups.Count} groups locally? {lines.Length-groups.Count} invalid or duplicate lines skipped. No group will be joined."))return;
            foreach(var id in groups)data.Put(id,id).Star=true;
            Save();FilterLibrary();status.Text=$"Starred {groups.Count} groups.";
        }),Label("One group ID or profile link per line")));
        DockTop(p,Label("Group ban review",18));
        DockTop(p,Label("Import a plain text list of user IDs or profile URLs, one per line. Review and confirm each ban individually. The list is discarded when this window closes."));
        DockTop(p,Row(Local("Import for review",()=>{
            var pick=new OpenFileDialog{Filter="User list|*.txt;*.csv"};
            if(pick.ShowDialog(this)!=true || new FileInfo(pick.FileName).Length>4000000)return;
            reviewGroup=main.GroupId;
            review.Clear();
            var lines=File.ReadAllLines(pick.FileName);
            foreach(var id in lines.Select(Id).Where(id=>id?.StartsWith("usr_")==true && id!=ownerId).Distinct())
                review.Add(new(){Id=id!,Name="Unresolved",Status="Pending"});
            bans.ItemsSource=review.ToArray();status.Text=$"{review.Count} ready to review for {reviewGroup}. Skipped {lines.Length-review.Count} invalid, duplicate or own entries. No bans sent.";
        }),Btn("Review selected ban",ReviewBan)));
        p.Children.Add(bans);
    }
    async Task ReviewBan()
    {
        if(bans.SelectedItem is not CompanionEntry x || x.Status!="Pending" || main.GroupId!=reviewGroup)return;
        var user=await api.GetExactUserIdentityAsync(x.Id);
        if(user?.UserId!=x.Id)throw new InvalidOperationException("Unable to confirm user identity.");
        x.Name=user.DisplayName;bans.Items.Refresh();
        var target=new GroupBanTarget(reviewGroup,x.Id,x.Name,ownerId);
        x.Status=await GroupBanWorkflow.RunAsync(target,()=>Valid()&&main.GroupId==reviewGroup&&bans.SelectedItem==x?target:null,
            t=>GroupBanWorkflow.CanBanAsync(api,t),async t=>
                await ModerationDialogHelper.ShowModerationDialogAsync("ban",t.GroupId,t.UserId,t.DisplayName),
            (t,r)=>ModerationDialogHelper.ExecuteModerationActionAsync(t.GroupId,r,api,App.Services.GetRequiredService<IModerationService>()));
        status.Text=x.Status;bans.Items.Refresh();
    }
    async Task EditCreation(CompanionEntry x)
    {
        var path=PathFor(x.Id);
        var record=await Social.SocialAsync(path,Valid);
        if((string?)record["authorId"]!=ownerId || (string?)record["id"]!=x.Id)throw new InvalidOperationException("Only your own creations can be edited.");
        var name=Box(390,"Name",record["name"]?.ToString()??"");var desc=Box(390,"Description",record["description"]?.ToString()??"");
        desc.Height=140;desc.AcceptsReturn=true;desc.TextWrapping=TextWrapping.Wrap;
        var panel=new StackPanel{Margin=new(18)};
        var pop=new Window{Title="Edit "+x.Kind,Content=panel,Background=Background,Foreground=Foreground,Owner=this,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,SizeToContent=SizeToContent.WidthAndHeight};
        panel.Children.Add(Label(x.Id));panel.Children.Add(Label("Name"));panel.Children.Add(name);panel.Children.Add(Label("Description"));panel.Children.Add(desc);
        byte[]? cover=null;
        var preview=new Image{Height=130,Visibility=Visibility.Collapsed,Stretch=Stretch.Uniform};
        var choose=new Button{Content="Choose a PNG cover",Margin=new(3)};
        choose.Click+=(_,_)=>{
            var picker=new OpenFileDialog{Filter="PNG image|*.png"};
            if(picker.ShowDialog(pop)!=true)return;
            try
            {
                if(new FileInfo(picker.FileName).Length>10_000_000)throw new InvalidDataException();
                var bytes=File.ReadAllBytes(picker.FileName);
                var bitmap=new System.Windows.Media.Imaging.BitmapImage();
                using var input=new MemoryStream(bytes);
                bitmap.BeginInit();bitmap.CacheOption=System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                bitmap.DecodePixelWidth=400;bitmap.StreamSource=input;bitmap.EndInit();
                preview.Source=bitmap;preview.Visibility=Visibility.Visible;cover=bytes;
            }
            catch {cover=null;preview.Visibility=Visibility.Collapsed;MessageBox.Show(pop,"Choose a valid PNG smaller than 10 MB.");}
        };
        panel.Children.Add(choose);panel.Children.Add(preview);
        var update=new Button{Content="Review changes",Margin=new(3)};update.Click+=(_,_)=>pop.DialogResult=true;panel.Children.Add(update);
        if(pop.ShowDialog()!=true || name.Text.Trim()=="" || !Confirm($"Publish changes to {x.Name} ({x.Id})?"))return;
        var patch=new JObject{["name"]=name.Text.Trim(),["description"]=desc.Text};
        if(cover!=null)
        {
            if(!Confirm("Upload this PNG to your VRChat gallery and use it as the cover? The gallery copy may remain if the cover change fails. Only upload images you have reviewed for private metadata."))return;
            patch["imageUrl"]=await Social.UploadCompanionImageAsync(cover,Valid);
        }
        var updated=await Social.SocialAsync(path,Valid,HttpMethod.Put,patch);
        if((string?)updated["id"]!=x.Id || (string?)updated["name"]!=name.Text.Trim())
            throw new InvalidOperationException("Change not confirmed. Refresh the creation before retrying.");
        x.Name=name.Text.Trim();Save();FilterLibrary();RecordAction("Creation details confirmed");
        status.Text=cover!=null && (string?)updated["imageUrl"]!=(string?)patch["imageUrl"]?
            "Details saved. Cover change unconfirmed. Check the creation and your gallery.":"Updated creation.";
    }
    Process? game;
    bool firstPoll=true,restarted,published,polling;
    string? lastPublic,roomKey,logPath,publicCheck;
    DateTimeOffset atNextCheck;
    long offset;
    DateTimeOffset nextInbox,nextFriends,lastSample,flushAt;
    WorldInfo? world;
    List<InstanceUser> previous=[];
    FileSystemWatcher? watcher;
    void WatchPhotos()
    {
        watcher?.Dispose();watcher=null;
        if(!data.TagPhotos||!Directory.Exists(data.PhotoFolder))return;
        watcher=new FileSystemWatcher(data.PhotoFolder,"*.png"){IncludeSubdirectories=true};
        watcher.Created+=(_,e)=>{
            if(Path.GetFileName(Path.GetDirectoryName(e.FullPath))=="VRCGT")return;
            Dispatcher.InvokeAsync(async()=>{
                if(!Valid()||!data.TagPhotos||world==null || rooms.GetCurrentInstance()?.SessionKey!=roomKey)return;
                var snapshot=world;
                await Task.Delay(1800);
                if(Valid()&&data.TagPhotos)TagPhoto(e.FullPath,snapshot);
            });
        };
        watcher.EnableRaisingEvents=true;
    }
    void TagPhoto(string file,WorldInfo snapshot)
    {
        try
        {
            var directory=Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(file)!,"VRCGT"));
            CompanionLocal.Photo(file,Path.Combine(directory.FullName,Path.GetFileName(file)),snapshot.Id,snapshot.Name);
            RecordAction("Photo copy tagged");
            status.Text="Tagged a copy with "+snapshot.Name;
        }
        catch {status.Text="Could not tag photo. Check the PNG or an existing copy.";}
    }
    void TagOne()
    {
        if(world==null||rooms.GetCurrentInstance()?.SessionKey!=roomKey)throw new InvalidOperationException("Join a room first.");
        var pick=new OpenFileDialog{Filter="PNG image|*.png"};
        if(pick.ShowDialog(this)==true && Confirm($"Tag a copy with {world.Name}?"))TagPhoto(pick.FileName,world);
    }
    void TrackGame()
    {
        if(game!=null && game.HasExited)
        {
            var crashed=game.ExitCode!=0;game.Dispose();game=null;
            if(crashed && data.Restart && !restarted && lastPublic!=null && PublicAddress(lastPublic))
            {
                if(data.CanRecover(DateTimeOffset.UtcNow) && Valid())
                {
                    restarted=true;
                    data.LastRecovery=DateTimeOffset.UtcNow;
                    Save();
                    Open("vrchat://launch?id="+lastPublic);
                }
                else status.Text="Automatic restart paused after a recent recovery.";
            }
            lastPublic=null;
        }
        if(game==null)
        {
            var clients=Process.GetProcessesByName("VRChat");
            game=clients.FirstOrDefault();
            foreach(var extra in clients.Skip(1))extra.Dispose();
            if(game!=null && !firstPoll && data.Launch && CompanionLocal.Approved(data.Apps,ownerId,data.LaunchApproval))
                foreach(var path in data.Apps)
                    if(CompanionLocal.LocalExe(path))Process.Start(new ProcessStartInfo(path){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(path)!})?.Dispose();
        }
        if(firstPoll)WatchPhotos();firstPoll=false;
    }
    void ReadVideos(bool changed)
    {
        var file=Directory.GetFiles(LocalEncounterHistoryReader.DefaultDirectory,"output_log_*.txt").OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
        if(file==null){ videos.Items.Clear();logPath=null;offset=0;return; }
        using var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        var batch=CompanionLocal.ReadRoomMedia(stream,offset,changed||file!=logPath);
        logPath=file;
        offset=batch.Offset;
        if(batch.Clear)videos.Items.Clear();
        if(batch.Text.Length>0)RecordVideos(batch.Text);
    }
    void RecordVideos(string text)
    {
        foreach(var link in CompanionLocal.Videos(text))
        {
            if(videos.Items.Contains(link))continue;
            videos.Items.Insert(0,link);if(videos.Items.Count>100)videos.Items.RemoveAt(100);
            data.Log("Video",new Uri(link).Host,"View the current URL in Live room");
        }
    }
    void ClearRoomPresence()
    {
        if(published)App.Services.GetService<IDiscordPresenceService>()?.ClearPresence();
        published=false;
        sharing.Text="No public room shared.";
    }
    async void Poll(object? sender,EventArgs args)
    {
        if(!Valid()){Close();return;}
        if(polling)return;polling=true;
        try
        {
            TrackGame();
            var room=rooms.GetCurrentInstance();
            var changed=roomKey!=room?.SessionKey;
            if(changed)
            {
                ClearRoomPresence();previous=[];videos.Items.Clear();world=null;
                roomKey=room?.SessionKey;
                if(room!=null)
                {
                    world=new WorldInfo{Id=room.WorldId,Name=room.WorldId};
                    var resolved=await api.GetWorldAsync(room.WorldId);
                    if(!Valid() || rooms.GetCurrentInstance()?.SessionKey!=roomKey){roomKey=null;world=null;return;}
                    if(resolved?.Id==room.WorldId)world=resolved;
                    data.Log("Room",world.Name,room.WorldId);
                }
            }
            if(changed || room==null || (!data.Presence&&!data.Restart))lastPublic=null;
            if(room!=null && (data.Presence||data.Restart) && PublicAddress(room.FullLocation) &&
                (room.SessionKey!=publicCheck || atNextCheck<=DateTimeOffset.UtcNow))
            {
                publicCheck=room.SessionKey;atNextCheck=DateTimeOffset.UtcNow.AddMinutes(2);
                var details=await api.GetInstanceAsync(room.WorldId,room.InstanceId);
                if(!Valid()||rooms.GetCurrentInstance()?.SessionKey!=room.SessionKey)return;
                lastPublic=details?.Access=="public" && details.WorldId==room.WorldId && (details.InstanceId==room.InstanceId || details.InstanceId==room.FullLocation)
                    ?room.FullLocation:null;
                if(lastPublic==null)ClearRoomPresence();
            }
            var current=room==null?new List<InstanceUser>():rooms.GetLocalUsers();
            var at=DateTimeOffset.UtcNow;
            var elapsed=(int)(at-lastSample).TotalSeconds;lastSample=at;
            foreach(var u in current)
            {
                if(!previous.Any(p=>p.UserId==u.UserId&&p.DisplayName==u.DisplayName))data.Log("Join",u.DisplayName,"Observed in room");
                else if(elapsed is >0 and <=25 && data.Entries.TryGetValue(u.UserId,out var person) && person.Friend)person.Together+=elapsed;
            }
            foreach(var u in previous.Where(p=>!current.Any(c=>c.UserId==p.UserId&&c.DisplayName==p.DisplayName)))data.Log("Leave",u.DisplayName,"Left room");
            previous=current;players.ItemsSource=current;occupants.ItemsSource=current;
            now.Text=room==null?"No current room":$"{current.Count} players observed";
            roomSummary.Text=room==null?"No active VRChat room detected":$"{world?.Name}   ·   {current.Count} observed   ·   Capacity {world?.Capacity}   ·   Since {room.DetectedAt:t}";
            if(room!=null)
            {
                if(lastPublic!=null&&data.Presence&&world!=null&&App.Services.GetService<IDiscordPresenceService>() is DiscordPresenceService rpc)
                    published=rpc.ShowPublicRoom(lastPublic,world,current.Count);
                sharing.Text = published && world != null && lastPublic != null && data.Presence
                    ? $"Discord presence requested · {world.Name} · {current.Count} players · public join link and thumbnail"
                    : "No public room shared. Public presence includes the world name, image, player count and join link.";
                ReadVideos(changed);
            }
            RefreshFeed();
            if(changed || room!=null && at>=flushAt){Save();flushAt=at.AddMinutes(1);}
            if(!busy&&data.Monitor && at>=nextInbox){nextInbox=at.AddMinutes(1);await Run(Notifications);}
            if(!busy&&data.Monitor && at>=nextFriends){nextFriends=at.AddMinutes(2);await Run(()=>Friends(false));}
        }
        catch {status.Text="Live monitoring could not complete this check. Verify VRChat, local files and permissions.";}
        finally {polling=false;}
    }
}
