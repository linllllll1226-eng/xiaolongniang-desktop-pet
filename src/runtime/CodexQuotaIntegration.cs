using System;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace WhiteDragon {
public sealed partial class PetWindow {
    readonly DispatcherTimer codexQuotaTimer=new DispatcherTimer(DispatcherPriority.Background) { Interval=TimeSpan.FromSeconds(30) };
    readonly FocusBadge codexQuotaBadge=new FocusBadge(false,2);
    CodexQuotaLog codexQuotaLog;
    CodexQuotaSnapshot codexQuota;
    TextBlock codexQuotaShort,codexQuotaWeekly;
    bool codexQuotaReading;
    string codexQuotaPendingDay,codexQuotaBubbleText;
    long codexQuotaStartupDeadline,codexQuotaBubbleUntil;

    void BuildCodexQuotaMenu() {
        var root=MenuEntry("Codex 额度","\uE9D2",null);
        codexQuotaShort=PetMenuTheme.Text("",12,"#60466F");
        codexQuotaWeekly=PetMenuTheme.Text("",12,"#60466F");
        root.Items.Add(Card(new Border { Child=codexQuotaShort,Padding=new Thickness(12,8,12,6) }));
        root.Items.Add(Card(new Border { Child=codexQuotaWeekly,Padding=new Thickness(12,5,12,8) }));
        root.SubmenuOpened+=delegate { RefreshCodexQuotaMenu(DateTimeOffset.UtcNow); ReadCodexQuota(); };
        menu.Items.Add(root);
        RefreshCodexQuotaMenu(DateTimeOffset.UtcNow);
    }

    void StartCodexQuota() {
        string codexHome=Environment.GetEnvironmentVariable("CODEX_HOME");
        if(String.IsNullOrWhiteSpace(codexHome))codexHome=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex");
        string sessions=null;
        try { sessions=Path.Combine(codexHome,"sessions"); } catch(ArgumentException) {}
        codexQuotaLog=new CodexQuotaLog(sessions);
        PrepareCodexQuotaStartup(DateTimeOffset.Now,clock.ElapsedMilliseconds);
        codexQuotaTimer.Tick+=delegate { ReadCodexQuota(); };
        codexQuotaTimer.Start();
        ReadCodexQuota();
    }

    async void ReadCodexQuota() {
        if(codexQuotaLog==null||codexQuotaReading||closed)return;
        codexQuotaReading=true;
        try {
            var snapshot=await Task.Run(()=>codexQuotaLog.Read(DateTimeOffset.UtcNow));
            if(closed)return;
            codexQuota=snapshot;
            RefreshCodexQuotaMenu(DateTimeOffset.UtcNow);
        } finally { codexQuotaReading=false; }
    }

    static string QuotaDay(DateTimeOffset now) { return now.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture); }

    void PrepareCodexQuotaStartup(DateTimeOffset now,long elapsed) {
        string day=QuotaDay(now);
        codexQuotaPendingDay=preferences.CodexQuotaStartupDay==day?null:day;
        codexQuotaStartupDeadline=elapsed+20000;
    }

    void UpdateCodexQuotaBadge(long elapsed,DateTimeOffset now) {
        if(codexQuotaPendingDay==null&&elapsed>=codexQuotaBubbleUntil&&codexQuotaBadge.Layer.Opacity<=0)return;
        bool blocked=!IsVisible||behavior.Hidden||behavior.MenuOpen||behavior.Pressed||flight.Active||FocusSuppressesDaily;
        if(codexQuotaPendingDay!=null) {
            if(elapsed>=codexQuotaStartupDeadline||codexQuotaPendingDay!=QuotaDay(now))codexQuotaPendingDay=null;
            else if(codexQuota!=null&&!blocked) {
                codexQuotaBubbleText=StartupQuotaText("5 小时",codexQuota.Short,now)+"\n"+StartupQuotaText("每周",codexQuota.Weekly,now);
                codexQuotaBubbleUntil=elapsed+8000;
                preferences.CodexQuotaStartupDay=codexQuotaPendingDay;
                codexQuotaPendingDay=null;
                Save();
            }
        }
        bool visible=!blocked&&elapsed<codexQuotaBubbleUntil;
        if(!visible&&codexQuotaBadge.Layer.Opacity<=0)return;
        Rect area=CurrentWorkArea();
        codexQuotaBadge.Place(bodyWidth,RigPadding,new Rect(area.Left-Left+4,area.Top-Top+4,Math.Max(1,area.Width-8),Math.Max(1,area.Height-8)));
        codexQuotaBadge.Update(elapsed,visible,blocked,"Codex 额度",codexQuotaBubbleText,0);
    }

    static string StartupQuotaText(string label,CodexQuotaWindow data,DateTimeOffset now) {
        if(data==null)return label+" · 等待用量记录";
        if(!data.IsCurrent(now))return label+" · 已到重置时间，待刷新";
        return label+" · "+data.RemainingText+" · "+data.ResetText+" 重置";
    }

    void RefreshCodexQuotaMenu(DateTimeOffset now) {
        codexQuotaShort.Text=QuotaText("5 小时额度",codexQuota==null?null:codexQuota.Short,now);
        codexQuotaWeekly.Text=QuotaText("每周额度",codexQuota==null?null:codexQuota.Weekly,now);
    }

    static string QuotaText(string label,CodexQuotaWindow data,DateTimeOffset now) {
        if(data==null)return label+"\n等待 Codex 用量记录";
        if(!data.IsCurrent(now))return label+"\n已到重置时间，等待 Codex 更新";
        return label+" · 剩余 "+data.RemainingText+"\n"+data.ResetText+" 重置";
    }
}
}
