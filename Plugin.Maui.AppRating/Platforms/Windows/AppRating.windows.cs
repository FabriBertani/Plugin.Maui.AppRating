using Microsoft.UI.Dispatching;
using Windows.Services.Store;
using Launcher = Windows.System.Launcher;

namespace Plugin.Maui.AppRating;

internal partial class AppRatingImplementation : IAppRating
{
    /// <summary>
    /// If set to true, exceptions will be thrown when an error occurs.
    /// </summary>
    public bool ThrowErrors { get;  set; }

    /// <summary>
    /// Open an in-app review popup of your current application.
    /// </summary>
    /// <param name="isTestOrDebugMode">Ignored on Windows. Android uses <c>FakeReviewManager</c> when this is <see langword="true"/>, and iOS and Mac Catalyst skip StoreKit.</param>
    /// <remarks>
    /// To use this method the <b>Target Version</b> must be 10.0.17763 or above.
    /// <paramref name="isTestOrDebugMode"/> does not change behavior on Windows. Unpackaged apps that are not associated with a Store listing fail with <see cref="InvalidOperationException"/> when <see cref="ThrowErrors"/> is <see langword="true"/>.
    /// </remarks>
    public async Task PerformInAppRateAsync(bool isTestOrDebugMode)
    {
        _ = isTestOrDebugMode;

        var dispatcher = DispatcherQueue.GetForCurrentThread()
            ?? WindowStateManager.Default.GetActiveWindow()?.DispatcherQueue
                ?? throw new InvalidOperationException("No UI dispatcher is available for in-app review.");

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        if (!dispatcher.TryEnqueue(DispatcherQueuePriority.Normal, () =>
        {
            _ = RequestReviewAsync();

            async Task RequestReviewAsync()
            {
                try
                {
                    var storeContext = StoreContext.GetDefault();
                    WinRT.Interop.InitializeWithWindow.Initialize(storeContext, GetWindowHandle());

                    var result = await storeContext.RequestRateAndReviewAppAsync();

                    switch (result.Status)
                    {
                        case StoreRateAndReviewStatus.Succeeded:
                            tcs.TrySetResult(true);
                            break;
                        case StoreRateAndReviewStatus.CanceledByUser:
                            System.Diagnostics.Trace.TraceInformation("ACTION CANCELED: In-app rating action canceled by user.");
                            tcs.TrySetResult(true);
                            break;
                        case StoreRateAndReviewStatus.Error:
                            System.Diagnostics.Trace.TraceError("There was an error trying to open in-app rating.");
                            tcs.TrySetException(new InvalidOperationException("There was an error trying to open in-app rating."));
                            break;
                        case StoreRateAndReviewStatus.NetworkError:
                            System.Diagnostics.Trace.TraceError("Please check your internet connection first.");
                            tcs.TrySetException(new InvalidOperationException("Please check your internet connection first."));
                            break;
                        default:
                            tcs.TrySetException(new InvalidOperationException($"Store review finished with status {result.Status}."));
                            break;
                    }
                }
                catch (Exception ex)
                {
                    tcs.TrySetException(ex);
                }
            }
        }))
        {
            throw new InvalidOperationException("The UI dispatcher rejected the review request.");
        }

        try
        {
            await tcs.Task.ConfigureAwait(false);
        }
        catch (Exception ex) when (!ThrowErrors)
        {
            System.Diagnostics.Trace.TraceError($"Error message: {ex.Message}");
            System.Diagnostics.Trace.TraceError($"Stacktrace: {ex}");
        }
    }

    /// <summary>
    /// Perform rating on the current OS store app or open the store page on browser.
    /// </summary>
    /// <param name="appId">Identifier of the application, use <b>packageName</b> for Android,
    /// <b>applicationId</b> for iOS and/or <b>productId</b> for Windows</param>
    public Task PerformRatingOnStoreAsync(string appId)
    {
        return PerformRatingOnStoreAsync(productId: appId);
    }

    /// <summary>
    /// Perform rating on the current OS store app or open the store page on browser.
    /// </summary>
    /// <param name="packageName">Use <b>packageName</b> for Android.</param>
    /// <param name="applicationId">Use <b>applicationId</b> for iOS.</param>
    /// <param name="productId">Use <b>productId</b> for Windows</param>
    public async Task PerformRatingOnStoreAsync(string packageName = "", string applicationId = "", string productId = "")
    {
        if (string.IsNullOrEmpty(productId))
        {
            System.Diagnostics.Trace.TraceWarning("Please, provide the application ProductId for Microsoft Store.");

            return;
        }

        try
        {
            var success = await Launcher.LaunchUriAsync(new Uri($"ms-windows-store://review/?ProductId={productId}"));

            if (!success)
            {
                System.Diagnostics.Trace.TraceError("Microsoft Store URL could not be opened. The system returned 'false'.");

                if (ThrowErrors)
                    throw new InvalidOperationException("Failed to open Microsoft Store URL. The system was unable to handle the request.");
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceError("Cannot open rating because Microsoft Store was unable to launch.");

            if (ThrowErrors)
                throw;

            System.Diagnostics.Trace.TraceError($"Error message: {ex.Message}");
            System.Diagnostics.Trace.TraceError($"Stacktrace: {ex}");
        }
    }

    private static nint GetWindowHandle()
    {
        if (WindowStateManager.Default.GetActiveWindow() is MauiWinUIWindow active && active.WindowHandle != 0)
            return active.WindowHandle;

        if (Application.Current?.Windows.FirstOrDefault()?.Handler?.PlatformView is MauiWinUIWindow fallback && fallback.WindowHandle != 0)
            return fallback.WindowHandle;

        throw new InvalidOperationException("No active window handle is available for in-app review.");
    }
}