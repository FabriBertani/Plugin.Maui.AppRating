using Foundation;
using StoreKit;
using UIKit;

namespace Plugin.Maui.AppRating;

internal partial class AppRatingImplementation : IAppRating
{
    /// <summary>
    /// If set to true, exceptions will be thrown when an error occurs.
    /// </summary>
    public bool ThrowErrors { get; set; }

    /// <summary>
    /// Open in-app review popup of your current application.
    /// </summary>
    /// <param name="isTestOrDebugMode">When <see langword="true"/>, the StoreKit request is skipped.</param>
    public Task PerformInAppRateAsync(bool isTestOrDebugMode)
    {
        if (isTestOrDebugMode)
        {
            System.Diagnostics.Trace.TraceInformation("In-app review was skipped because isTestOrDebugMode is true. Apple has no fake review manager.");

            return Task.CompletedTask;
        }

        return MainThread.InvokeOnMainThreadAsync(RequestReview);
    }

    private void RequestReview()
    {
        var windowScene = UIApplication.SharedApplication?.ConnectedScenes?
            .OfType<UIWindowScene>()
            .FirstOrDefault(scene => scene.ActivationState == UISceneActivationState.ForegroundActive);

        if (windowScene is null)
        {
            const string message = "No foreground window scene is available for in-app review.";

            System.Diagnostics.Trace.TraceError(message);

            if (ThrowErrors)
                throw new InvalidOperationException(message);

            return;
        }

        if (OperatingSystem.IsMacCatalystVersionAtLeast(16, 1))
            AppStore.RequestReview(windowScene);
        else
            SKStoreReviewController.RequestReview(windowScene);
    }

    /// <summary>
    /// Perform rating on the current OS store app or open the store page on browser.
    /// </summary>
    /// <param name="appId">Identifier of the application, use <b>packageName</b> for Android,
    /// <b>applicationId</b> for iOS and/or <b>productId</b> for Windows</param>
    public async Task PerformRatingOnStoreAsync(string appId)
    {
        await PerformRatingOnStoreAsync(applicationId: appId);
    }

    /// <summary>
    /// Perform rating on the current OS store app or open the store page on browser.
    /// </summary>
    /// <param name="packageName">Use <b>packageName</b> for Android</param>
    /// <param name="applicationId">Use <b>applicationId</b> for iOS/MacCatalyst</param>
    /// <param name="productId">Use <b>productId</b> for Windows.</param>
    public async Task PerformRatingOnStoreAsync(string packageName = "", string applicationId = "", string productId = "")
    {
        if (!AppleAppId.TryNormalize(applicationId, out var appStoreId))
        {
            var errorMessage = "Please provide the numeric ApplicationId for the Apple App Store. An optional 'id' prefix is accepted.";

            System.Diagnostics.Trace.TraceError(errorMessage);

            if (ThrowErrors)
                throw new ArgumentException(errorMessage, nameof(applicationId));

            return;
        }

        try
        {
            var opened = await OpenUrlAsync(new NSUrl(AppleAppId.MacReviewUrl(appStoreId)));

            if (!opened)
                opened = await OpenUrlAsync(new NSUrl(AppleAppId.HttpsReviewUrl(appStoreId)));

            if (!opened)
            {
                System.Diagnostics.Trace.TraceError("The App Store URL could not be opened. The system returned 'false'.");

                if (ThrowErrors)
                    throw new InvalidOperationException("Failed to open App Store URL. The system was unable to handle the request.");
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceError("Cannot open rating because App Store was unable to launch.");

            if (ThrowErrors)
                throw;

            System.Diagnostics.Trace.TraceError($"Error message: {ex.Message}");
            System.Diagnostics.Trace.TraceError($"Stacktrace: {ex}");
        }
    }

    private static Task<bool> OpenUrlAsync(NSUrl url)
        => MainThread.InvokeOnMainThreadAsync(() =>
            UIApplication.SharedApplication.OpenUrlAsync(url, new UIApplicationOpenUrlOptions()));
}