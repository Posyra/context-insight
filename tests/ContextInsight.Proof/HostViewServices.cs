using System.Reflection;
using System.Reactive.Disposables;
using Everywhere.Modding.Testing;
using Everywhere.Views;

namespace Posyra.ContextInsight.Proof;

// The test SDK builds an isolated container without publishing the app's static locator.
// Both UserProfilePresenter and ModAttachmentContentHost resolve through that locator.
internal static class HostViewServices
{
    public static IDisposable Install(IModTestContext host)
    {
        var field = typeof(MainView).Assembly.GetType("Everywhere.Common.ServiceLocator")?
            .GetField("_serviceProvider", BindingFlags.NonPublic | BindingFlags.Static);
        if (field is null || field.GetValue(null) is not null) return Disposable.Empty;
        field.SetValue(null, host.Services);
        return Disposable.Create(() => field.SetValue(null, null));
    }
}
