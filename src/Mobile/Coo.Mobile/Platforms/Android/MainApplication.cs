using Android.App;
using Android.Runtime;

namespace Coo.Mobile;

[Application]
public class MainApplication(IntPtr handle, JniHandleOwnership ownership) : MauiApplication(handle, ownership)
{
    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();

    public override void OnCreate()
    {
        base.OnCreate();

        // An alarm can start this process with no window: the reminder asks the log, freshly synced, before it shows.
        Coo.Mobile.Platform.Notifications.ReminderReceiver.StillDue = Background.IsReminderStillDueAsync;
    }
}
