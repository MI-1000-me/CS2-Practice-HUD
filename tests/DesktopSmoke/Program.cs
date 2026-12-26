using System;
using System.Linq;
using System.Windows.Controls.Primitives;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PracticeHud.Core;
using PracticeHud.Desktop.Views;
using PracticeHud.GameEnvironment;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Reflection;
using System.Threading.Tasks;
using PracticeHud.Desktop;
using Forms=System.Windows.Forms;
class Test
{
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length >= 2 && Guid.TryParseExact(args[1],"N",out var childId))
            return InstanceChecks.Child(args[0], childId);
        var id=Guid.NewGuid();
        string folder=InstanceChecks.Folder(id);
        Directory.CreateDirectory(folder);
        try
        {
            InstanceChecks.Race(id);
            InstanceChecks.Widget(id).GetAwaiter().GetResult();
            return RunPanel(id);
        }
        finally
        {
            foreach (var file in Directory.GetFiles(folder,"*.owner")) File.Delete(file);
            File.Delete(Path.Combine(folder,"practice-v1.json"));
            string runs = Path.Combine(folder,"practice-v1.runs");
            if (Directory.Exists(runs))
            {
                foreach (var file in Directory.GetFiles(runs)) File.Delete(file);
                Directory.Delete(runs);
            }
            var logs = Path.Combine(folder,"logs");
            if (Directory.Exists(logs)) Directory.Delete(logs,true);
            Directory.Delete(folder);
        }
    }

    static int RunPanel(Guid id)
    {
        var app = new App(InstanceChecks.Folder(id),InstanceChecks.Scope(id));

        app.InitializeComponent();
        System.Diagnostics.Process successor=null;
        int result=1;
        app.Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                await Task.Delay(300);
                var panel=(MainWindow)app.MainWindow;
                T Element<T>(string name) => (T)panel.FindName(name);
                void Check(bool ok,string msg) {if(!ok) throw new Exception(msg); Console.WriteLine("PASS "+msg);}
                var tray=(Forms.NotifyIcon)typeof(App).GetField("tray",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(app)!;
                var menu=tray.ContextMenuStrip;
                Check(tray.Visible && tray.Icon!=null && menu.Items.Count==2,"Tray commands");
                var menuState=PracticeHud.Transport.LiveState.Offline;
                var live=new PracticeHud.Transport.LiveState("map",true,new MotionSample(1,TimeSpan.Zero,new(3,4,0),true),null);
                Check(App.ConnectionText(menuState,0,0)=="插件未连接" &&
                    App.ConnectionText(menuState,99,0)=="已连接 · 等待地图","separate plugin and map readiness");
                Check(App.ConnectionText(live with { Alive=false },99,0).Contains("等待角色") &&
                    App.ConnectionText(live,99,399).Contains("采集中") &&
                    App.ConnectionText(live,99,400).Contains("数据超时") &&
                    App.ConnectionText(live,0,0)=="插件未连接","collection requires fresh samples and active connection");
                var tabs=Element<StackPanel>("Tabs");
                var ws=Element<ContentControl>("Workspace");
                var home=ws.Content;
                for(int n=7;n>=0;n--){
                    ((Button)tabs.Children[n]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check((ws.Content==home)==(n==0) && ((Button)tabs.Children[n]).IsTabStop,"Navigation "+n);
                }
                // Keep the fixture independent of the local user's current report.
                var status=(DispatcherTimer)typeof(App).GetField("status",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(app)!;
                status.Stop();
                var journal = new PracticeJournal();
                for (int n=1;n<=10;n++)
                {
                    journal.Begin(n%2==0 ? "de_mirage" : "de_dust2",0);
                    for(int i=0;i<(n==9 ? 205 : 12);i++)
                    {
                        bool good=i<n;
                        int time = n==9 ? i*400 : i/3*1000 + i%3*100;
                        if(n!=9 && i%3==0) journal.Groups.Mouse(true,time);
                        var sample=new MotionSample(i,TimeSpan.FromMilliseconds(time),new(good?12:117,0,0),true);
                        journal.Add(new Assessment(new Shot(sample,"weapon_ak47",73.1),
                            good ? Verdict.Good : Verdict.Bad,good ? "已停稳" : "未停稳"));
                    }
                    journal.End(now:90000);
                }
                var update=typeof(MainWindow).GetMethod("UpdatePractice",BindingFlags.NonPublic|BindingFlags.Instance)!;
                update.Invoke(panel,new object[]{journal.Report,null});
                T Find<T>(string name) => (T)((FrameworkElement)ws.Content).FindName(name);
                void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                void Capture(string name,Window view=null)
                {
                    view ??= panel;
                    view.UpdateLayout();
                    if (Environment.GetEnvironmentVariable("HUD_CAPTURE") is not string dir) return;
                    var bitmap=new RenderTargetBitmap((int)view.ActualWidth,(int)view.ActualHeight,96,96,PixelFormats.Pbgra32);
                    bitmap.Render(view);
                    var encoder=new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using var file=System.IO.File.Create(System.IO.Path.Combine(dir,name+".png"));
                    encoder.Save(file);
                }
                Check(Find<ItemsControl>("Shots").Items.Count==5 && Find<Panel>("Bars").Children.Count==10,"Dashboard history and five practices");
                Capture("dashboard-test");
                Check(Element<Button>("EnvironmentButton").Content.ToString().Contains("未知环境"),"isolated mode status");
                var modeWindow=new ModeWindow(panel.Modes){Owner=panel};
                modeWindow.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Check(!modeWindow.Practice.IsEnabled && !modeWindow.Online.IsEnabled && !modeWindow.Launch.IsEnabled,
                    "missing game disables mutation and launch");
                var fixture=new ModeView(new(new(@"D:\Steam\steamapps\common\Counter-Strike Global Offensive",
                    "steam.exe",null),GameMode.Practice,false,true,true,true,true,true),true,false,null);
                modeWindow.Draw(fixture);
                Check(modeWindow.Online.IsEnabled && !modeWindow.Practice.IsEnabled && modeWindow.Launch.IsEnabled,
                    "practice mode actions");
                Capture("environment-test",modeWindow);
                modeWindow.Draw(fixture with { Current=fixture.Current with { HudInstalled=false } });
                Check(!modeWindow.Launch.IsEnabled && modeWindow.Online.IsEnabled,
                    "missing practice plugin allows switch back but not practice launch");
                modeWindow.Draw(fixture with {Current=fixture.Current with {Running=true}});
                Check(!modeWindow.Online.IsEnabled && !modeWindow.Launch.IsEnabled,"running game blocks switch");
                modeWindow.Close();
                Click(Element<Button>("Theme"));
                var smallMode=new ModeWindow(panel.Modes){Owner=panel,Width=430,Height=460};
                smallMode.Show();
                var onlineView=fixture with {Current=fixture.Current with {Mode=GameMode.Online,Bots=false,
                    Fingerprint=new string('A',64), ModesHash=new string('B',64), Steam=fixture.Current.Steam with {BuildId="123"}}};
                smallMode.Draw(onlineView);
                Check(!smallMode.Launch.IsEnabled && smallMode.ConfirmBaseline.Visibility==Visibility.Visible &&
                    smallMode.Mode.Text=="联机待核对","unconfirmed online files have separate status");
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Capture("environment-unconfirmed-test",smallMode);
                var confirm=smallMode.ConfirmBaseline;
                Check(confirm.IsVisible && confirm.TranslatePoint(new Point(),smallMode).Y+confirm.ActualHeight<=smallMode.ActualHeight &&
                    confirm.ActualWidth>=confirm.DesiredSize.Width && !smallMode.Launch.IsVisible,"compact verification action remains visible");
                smallMode.Draw(onlineView with {Baseline=new OnlineBaseline("123",new string('A',64),new string('B',64))});
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Check(smallMode.Practice.IsEnabled && !smallMode.Online.IsEnabled && smallMode.Launch.IsEnabled,"compact online actions");
                Capture("environment-light-test",smallMode);
                var ready=onlineView with {Baseline=new OnlineBaseline("123",new string('A',64),new string('B',64))};
                smallMode.Draw(ready with {Current=ready.Current with {Steam=ready.Current.Steam with { Blocked="常驻启动项冲突" }}});
                Check(!smallMode.Launch.IsEnabled && smallMode.Mode.Text=="联机待核对","matching files do not mask conflicting launch options");
                smallMode.Draw(onlineView with { Current=onlineView.Current with {Running=true} });
                Check(!smallMode.Launch.IsEnabled && smallMode.ConfirmBaseline.Visibility==Visibility.Collapsed,
                    "cannot confirm new baseline with game running");
                smallMode.Close();
                Click((Button)tabs.Children[5]);
                Check(ws.Content is EnvironmentLog && panel.Modes.Entries.Count>0,"environment log connected");
                await Task.Delay(400);
                var console = (RichTextBox)((EnvironmentLog)ws.Content).FindName("ConsoleText");
                string LogText()=>new System.Windows.Documents.TextRange(console.Document.ContentStart,console.Document.ContentEnd).Text;
                Check(console.IsReadOnly && LogText().Contains("[System/INFO]") && LogText().Contains("[Environment/"), "runtime log connected");
                var logView=(EnvironmentLog)ws.Content;
                var filter=(TextBox)logView.FindName("Search");
                var pause=(CheckBox)logView.FindName("Pause");
                Check(filter.Background == logView.FindResource("Intro"), "search follows log theme");
                pause.IsChecked=true;
                var original=LogText();
                filter.Text="environment/";
                await Task.Delay(450);
                Check(LogText()==original,"log pause preserves display");
                pause.IsChecked=false;
                await Task.Delay(450);
                Check(LogText().Contains("[Environment/") && !LogText().Contains("[System/INFO]"),
                    "log resumes with case-insensitive filter");
                filter.Clear();
                await Task.Delay(450);
                Check(LogText().Contains("[System/INFO]"),"reset log search");
                var modules=(ComboBox)logView.FindName("Module");
                modules.SelectedItem="Environment";
                await Task.Delay(450);
                Check(LogText().Contains("[Environment/") && !LogText().Contains("[System/INFO]"),"filter log module");
                var follow=(CheckBox)logView.FindName("Follow");
                follow.IsChecked=false;
                string frozen=LogText();
                panel.Modes.Failure(new IOException("Simulated log entry"));
                await Task.Delay(450);
                var latest=(Button)logView.FindName("Latest");
                Check(LogText()==frozen && latest.IsVisible,"log stays fixed while reading");
                Click(latest);
                Check(LogText().Contains("Operation failed reason=IOException") && !LogText().Contains("[System/INFO]") &&
                    follow.IsChecked==true,"catch up without clearing module filter");
                modules.SelectedIndex=0;
                Click((Button)tabs.Children[0]);
                Click(Element<Button>("Theme"));
                ItemsControl Rows()=>Find<ItemsControl>("Shots");
                void Enter(int row) { panel.UpdateLayout(); ((Overview.Entry)Rows().Items[row]).Open!(); panel.UpdateLayout(); }
                ScrollViewer Table() { panel.UpdateLayout(); return ((Overview)ws.Content).TableScroll!; }
                void Bottom() { Table().ScrollToBottom(); panel.UpdateLayout(); }
                void Top() { Table().ScrollToTop(); panel.UpdateLayout(); }
                Enter(0);
                Check(Rows().Items.Count==4 && Find<TextBlock>("Context").Text.Contains("de_mirage"),"Four mouse groups");
                Capture("groups-test");
                var weaponFilter=Find<TextBox>("WeaponFilter");
                weaponFilter.Text="AWP";
                Check(Rows().Items.Count==0,"filter out other weapons");
                weaponFilter.Text="ak47";
                Check(Rows().Items.Count==4,"match weapon key");
                var goodButton=Find<ToggleButton>("ShowGood");
                var badButton=Find<ToggleButton>("ShowBad");
                var otherButton=Find<ToggleButton>("ShowOther");
                void Toggle(ToggleButton button) {
                    button.IsChecked = !button.IsChecked;
                    button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                }
                Check(goodButton.IsChecked==true && badButton.IsChecked==true && otherButton.IsChecked==false,"graded openings selected by default");
                Toggle(goodButton);
                Check(Rows().Items.Count==0,"only failures with weapon query");
                Toggle(badButton);
                Check(Rows().Items.Count==0 && Find<TextBlock>("Empty").Text.Contains("请选择"),"no categories selected");
                Toggle(otherButton);
                Check(Rows().Items.Count==0,"other excludes graded openings");
                Toggle(goodButton);
                Check(Rows().Items.Count==4,"combine other and good");
                Click(Find<Button>("ClearFilters"));
                Check(weaponFilter.Text=="" && goodButton.IsChecked==true && badButton.IsChecked==true && otherButton.IsChecked==false &&
                    Rows().Items.Count==4,"clear both filters together");
                Enter(0);
                Check(Rows().Items.Count==3 && Rows().Items[0] is Overview.Entry {Interactive:false},"Three shots inside group");
                Click(Element<Button>("Theme"));
                var picker=Find<ListBox>("BurstList");
                var originalTitle=Find<TextBlock>("Title").Text;
                picker.SelectedIndex=1;
                Check(picker.Items.Count==4 && Find<TextBlock>("Title").Text!=originalTitle,"switch bursts in place");
                Capture("details-test");
                double previousWidth=panel.Width;
                panel.Width=470;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Check(Find<StackPanel>("BurstStepper").IsVisible,"narrow burst controls");
                Click(Find<Button>("PreviousBurst"));
                Check(picker.SelectedIndex==0 && !Find<Button>("PreviousBurst").IsEnabled &&
                    Find<TextBlock>("Title").Text==originalTitle,"step back to first filtered burst");
                Click(Find<Button>("NextBurst"));
                Check(picker.SelectedIndex==1,"step forward in compact view");
                panel.Width=previousWidth;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Click(Find<Button>("Back"));
                Check(Rows().Items[1] is Overview.Entry { LastViewed:true },"return highlights last viewed burst");
                Click(Find<Button>("Back"));
                Check(Rows().Items.Count==10,"Return to run list");
                Enter(1);
                journal.Begin("de_new");
                update.Invoke(panel,new object[]{journal.Report,null});
                Check(Find<TextBlock>("Context").Text.Contains("de_dust2"),"Keep selected run during update");
                Bottom();
                double offset=Table().VerticalOffset;
                Check(Rows().Items.Count==205 && offset>0 && Rows().ItemContainerGenerator.ContainerFromIndex(0)==null,"205 groups virtualized and scrollable");
                Capture("scroll-test");
                Enter(204);
                Click(Find<Button>("Back"));
                Check(Rows().Items.Count==205 && Math.Abs(Table().VerticalOffset-offset)<1,"Restore group offset");
                Click((Button)tabs.Children[0]);
                Click(Find<Button>("Details"));
                Check(Rows().Items.Count==11,"List includes active run");
                void MoreShots(int start,int end,bool hold)
                {
                    if (hold) journal.Groups.Mouse(true,start*400L);
                    for(int k=start;k<end;k++)
                    {
                        var sample=new MotionSample(k,TimeSpan.FromMilliseconds(k*400L),new(20,0,0),true);
                        journal.Add(new Assessment(new Shot(sample,"ak47",73),Verdict.Good,"已停稳"));
                    }
                    update.Invoke(panel,new object[]{journal.Report,null});
                }
                MoreShots(0,13,false);
                Enter(0);
                panel.Height=490;
                Bottom();
                MoreShots(13,14,false);
                Check(Rows().Items.Count==13 && Table().VerticalOffset>0,"groups stable during live shots");
                Top();
                Check(Rows().Items.Count==14,"top refreshes pinned groups");
                MoreShots(14,27,true);
                Enter(0);
                Bottom();
                MoreShots(27,28,false);
                Check(Rows().Items.Count==13 && Table().VerticalOffset>0,"shot view stable during live burst");
                panel.Height=760;
                var first=new ShotRow(1,"m4a1",15,76,Verdict.Good,"已停稳",100,Group:1,
                    Telemetry:new WeaponTelemetry(0,225,null,null,null,.09f,null,null,null,1));
                var next=first with {Number=2,ElapsedMs=194,Group=2,Verdict=Verdict.Excluded,Reason="连续射击"};
                Check(BurstReview.Join(first,next) && !BurstReview.Join(first,next with {Weapon="ak47"}) &&
                    !BurstReview.Join(first,next with {Verdict=Verdict.Good}),"merge only same weapon follow-ups");
                var air=next with {Reason="非地面或刚落地",Telemetry=first.Telemetry! with {RecoilIndex=2}};
                Check(BurstReview.Join(first,air) && !BurstReview.Join(first,air with {ElapsedMs=500}) &&
                    !BurstReview.Join(first,air with {Telemetry=null}),"air burst requires cadence and recoil");
                Click(Find<Button>("Back"));
                Click(Find<Button>("Back"));
                var burst=journal.Report.History[0] with { Good=1,Bad=0,Excluded=1,Shots=[next,first] };
                update.Invoke(panel,new object[]{new PracticeReport(null,[burst]),null});
                Enter(0);
                Check(Rows().Items.Count==1 && Find<TextBlock>("Exclusions").Text.Contains("连续射击 1"),"burst summary and exclusion breakdown");
                Enter(0);
                Check(Rows().Items.Count==2 && Rows().Items[0] is Overview.Entry {First:true} entry &&
                    entry.Fields[0].StartsWith("#1 ") && Find<TextBlock>("FirstVerdict").Text=="合格" &&
                    Find<Border>("Totals").Visibility==Visibility.Collapsed,"merged row opens on first shot");
                foreach (int width in new[]{470,720,1240})
                {
                    panel.Width=width;
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    var header = Find<Grid>("ColumnLabels");
                    var content = (ContentPresenter)Rows().ItemContainerGenerator.ContainerFromIndex(0);
                    var layout = (Grid)Rows().ItemTemplate.FindName(width<800 ? "Compact" : "Wide",content);
                    Check(Find<DockPanel>("BurstPane").IsVisible==(width==1240),"adaptive burst pane");
                    Check(layout.IsVisible && header.IsVisible == (width>=800) &&
                        (width<800 || Math.Abs(header.ActualWidth-layout.ActualWidth)<2) &&
                        Table().ScrollableWidth==0 && Find<Border>("FirstShot").IsVisible,
                        $"shot layout at {width}");
                }
                Click(Find<Button>("Back"));
                Click(Find<Button>("Back"));
                var oldRun=journal.Report.History[0] with { Status=RunEnd.Legacy, Good=300,
                    Shots=[new ShotRow(300,"ak47",10,70,Verdict.Good,"已停稳")] };
                update.Invoke(panel,new object[]{new PracticeReport(null,[oldRun]),null});
                Enter(0);
                Check(Find<TextBlock>("Context").Text.Contains("旧版明细不完整"),"Partial legacy run marked");
                Check(Rows().Items.Count==0 && otherButton.IsChecked==false,"legacy hidden on opening a new run");
                Toggle(otherButton);
                Check(Rows().Items.Count==1,"other reveals legacy records");
                Enter(0);
                Check(Find<Border>("FirstShot").Visibility==Visibility.Collapsed && Find<TextBlock>("RowsTitle").Text=="旧版逐枪记录","No synthetic mouse group for legacy shots");
                update.Invoke(panel,new object[]{journal.Report,null});
                Click(Element<Button>("Theme"));
                panel.Width=470;
                Click((Button)tabs.Children[0]);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Check(!Element<StackPanel>("Print").IsVisible && Find<Panel>("Bars").Children.Count==5,"Compact dashboard");
                Capture("small-test");
                Check(Element<Border>("Navigation").Width==54 && tabs.Children[7].IsVisible &&
                    Element<Button>("EnvironmentButton").IsVisible,"compact navigation and mode switch");
                panel.Width=1160;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Click(Element<Button>("Fold"));
                Check(Element<Border>("Navigation").Width==54,"manual collapse");
                Click(Element<Button>("Fold"));
                Check(Element<Border>("Navigation").Width==174,"manual expand");
                Click((Button)tabs.Children[6]);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var columns=Find<StackPanel>("Fields");
                Check(columns.Orientation==Orientation.Horizontal && columns.Children.Count==3 && columns.Children.Cast<StackPanel>().All(c=>c.Width<=340),"Three weapon columns");
                var groups=columns.Children.Cast<StackPanel>().ToArray();
                var names=groups.SelectMany(g=>g.Children.OfType<DockPanel>())
                    .Select(row=>((TextBlock)row.Children[2]).Text);
                Check(groups.Select(g=>g.Children.Count-1).SequenceEqual(new[]{10,13,11}) &&
                    names.Order().SequenceEqual(WeaponNames.Keys.Select(WeaponNames.Display).Order()),"All 34 weapons once");
                Capture("weapons-test");
                panel.Width=470;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Check(columns.Orientation==Orientation.Vertical,"Stacked weapon groups");
                var field=(TextBox)groups[0].Children.OfType<DockPanel>().First().Children[0];
                string saved=field.Text;
                field.Text="invalid";
                Check(field.BorderBrush==panel.FindResource("Fail"),"inline weapon validation");
                Click(Find<Button>("CancelButton"));
                Check(field.Text==saved,"discard unsaved limit");
                field.Text="72.5";
                panel.WindowState=WindowState.Minimized;
                await Task.Delay(200);
                await InstanceChecks.Repeat(id,false);
                Check(panel.WindowState==WindowState.Normal,"Restore from minimized");
                panel.Close();
                Check(!panel.IsVisible && tray.Visible,"Close to tray");
                await InstanceChecks.Repeat(id,true);
                Check(!panel.IsVisible,"Game Bar duplicate stays silent");
                await InstanceChecks.Repeat(id,false);
                Check(panel.IsVisible && Find<StackPanel>("Fields")==columns && field.Text=="72.5",
                    "Manual launch restores page and unsaved input");
                panel.Close();
                menu.Items[0].PerformClick();
                Check(panel.IsVisible,"Reopen panel");
                var runtime=(HudRuntime)typeof(App).GetField("hud",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(app)!;
                runtime.Receiver.Journal.Begin("shutdown-test");
                runtime.Receiver.Journal.Add(new Assessment(new Shot(new MotionSample(1,TimeSpan.Zero,new(0,0,0),true),"test",30),
                    Verdict.Good,"test"));
                var owner=(SingleInstanceManager)typeof(App).GetField("instance",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(app)!;
                owner.BeginExit();
                successor=InstanceChecks.StartSuccessor(id);
                result=0;
                menu.Items[1].PerformClick();
            } catch(Exception ex){Console.WriteLine(ex); app.Shutdown(1);}
        },DispatcherPriority.ApplicationIdle);
        app.Run();
        if (result==0)
        {
            using (successor)
                if (!successor.WaitForExit(15000) || successor.ExitCode!=0)
                    throw new Exception("Successor failed to load final history");
            Console.WriteLine("PASS History flushed before restart");
        }
        Console.WriteLine("App exited");
        return result;
    }
}
