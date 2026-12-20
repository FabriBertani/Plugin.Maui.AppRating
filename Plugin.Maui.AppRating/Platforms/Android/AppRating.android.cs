using Android.Content;
using Android.Content.PM;
using Android.OS;
using Google.Android.Play.Core.Review;
using Google.Android.Play.Core.Review.Testing;

namespace Plugin.Maui.AppRating;

internal partial class AppRatingImplementation : IAppRating
{
    private readonly Lock _rateLock = new();

    private TaskCompletionSource<bool>? _inAppRateTcs;

    /// <summary>
    /// If set to true, exceptions will be thrown when an error occurs.
    /// </summary>
    public bool ThrowErrors { get; set; }

    /// <summary>
    /// Open Android in-app review popup of your current application.
    /// </summary>
    public async Task PerformInAppRateAsync(bool isTestOrDebugMode = false)
    {
        TaskCompletionSource<bool> tcs;

        lock (_rateLock)
        {
            if (_inAppRateTcs is { Task.IsCompleted: false })
                throw new InvalidOperationException("In-app rating flow is already in progress.");

            tcs = _inAppRateTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        IReviewManager? manager = null;
        Android.Gms.Tasks.Task? request = null;

        try
        {
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                var activity = Platform.CurrentActivity
                    ?? throw new InvalidOperationException("No current Activity is available for in-app review.");

                manager = isTestOrDebugMode
                    ? new FakeReviewManager(activity)
                    : ReviewManagerFactory.Create(activity);

                request = manager.RequestReviewFlow()
                    ?? throw new InvalidOperationException("RequestReviewFlow returned no task.");

                request.AddOnCompleteListener(new ReviewRequestListener(manager, activity, tcs, ThrowErrors));
            });

            await tcs.Task.ConfigureAwait(false);
        }
        catch
        {
            tcs.TrySetCanceled();

            throw;
        }
        finally
        {
            try
            {
                request?.Dispose();

                manager?.Dispose();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceError($"Error disposing in-app review resources. {ex}");
            }

            lock (_rateLock)
            {
                if (ReferenceEquals(_inAppRateTcs, tcs))
                    _inAppRateTcs = null;
            }
        }
    }

    /// <summary>
    /// Perform rating on the current OS store app or open the store page on browser.
    /// </summary>
    /// <param name="appId">Identifier of the application, use <b>packageName</b> for Android,
    /// <b>applicationId</b> for iOS and/or <b>productId</b> for Windows</param>
    public Task PerformRatingOnStoreAsync(string appId)
    {
        return PerformRatingOnStoreAsync(packageName: appId);
    }

    /// <summary>
    /// Perform rating on the current OS store app or open the store page on browser.
    /// </summary>
    /// <param name="packageName">Use <b>packageName</b> for Android.</param>
    /// <param name="applicationId">Use <b>applicationId</b> for iOS.</param>
    /// <param name="productId">Use <b>productId</b> for Windows.</param>
    public Task PerformRatingOnStoreAsync(string packageName = "", string applicationId = "", string productId = "")
    {
        if (!string.IsNullOrEmpty(packageName))
        {
            var context = Platform.AppContext;

            var url = $"market://details?id={packageName}";

            try
            {
                Intent intent = new(Intent.ActionView, Android.Net.Uri.Parse(url));
                intent.AddFlags(ActivityFlags.NoHistory);
                if (Build.VERSION.SdkInt >= BuildVersionCodes.Lollipop)
                    intent.AddFlags(ActivityFlags.NewDocument);
                else
                    intent.AddFlags(ActivityFlags.ClearWhenTaskReset);
                intent.AddFlags(ActivityFlags.ClearTop);
                intent.AddFlags(ActivityFlags.NewTask | ActivityFlags.ResetTaskIfNeeded);

                context.StartActivity(intent);

                return Task.CompletedTask;
            }
            catch (PackageManager.NameNotFoundException nameNotFoundEx)
            {
                System.Diagnostics.Trace.TraceError("Cannot open rating because Google Play is not installed.");

                if (ThrowErrors)
                    throw;

                System.Diagnostics.Trace.TraceError($"Error message: {nameNotFoundEx.Message}");
                System.Diagnostics.Trace.TraceError($"Stacktrace: {nameNotFoundEx}");
            }
            catch (ActivityNotFoundException)
            {
                System.Diagnostics.Trace.TraceInformation("Google Play fails to load");

                // If Google Play fails to load, open the App link on the browser.
                var playStoreUrl = $"https://play.google.com/store/apps/details?id={packageName}";

                var browserIntent = new Intent(Intent.ActionView, Android.Net.Uri.Parse(playStoreUrl));
                browserIntent.AddFlags(ActivityFlags.NewTask | ActivityFlags.ResetTaskIfNeeded);

                context.StartActivity(browserIntent);

                return Task.CompletedTask;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceError("Unexpected error when opening rating.");

                if (ThrowErrors)
                    throw;

                System.Diagnostics.Trace.TraceError($"Error message: {ex.Message}");
                System.Diagnostics.Trace.TraceError($"Stacktrace: {ex}");
            }
        }
        else
        {
            System.Diagnostics.Trace.TraceWarning("Please, provide the application PackageName for Google Play Store.");
        }

        return Task.CompletedTask;
    }

    private sealed class ReviewRequestListener(IReviewManager manager,
                                               Android.App.Activity activity,
                                               TaskCompletionSource<bool> tcs,
                                               bool throwErrors)
        : Java.Lang.Object, Android.Gms.Tasks.IOnCompleteListener
    {
        private readonly IReviewManager _manager = manager;
        private readonly Android.App.Activity _activity = activity;
        private readonly TaskCompletionSource<bool> _tcs = tcs;
        private readonly bool _throwErrors = throwErrors;

        public void OnComplete(Android.Gms.Tasks.Task task)
        {
            if (!task.IsSuccessful)
            {
                Fail(task, "In-app review request failed.");

                return;
            }

            try
            {
                var reviewInfo = task.GetResult(Java.Lang.Class.FromType(typeof(ReviewInfo))) as ReviewInfo
                    ?? throw new InvalidOperationException("Review request returned no ReviewInfo.");

                if (MainThread.IsMainThread)
                    Launch(reviewInfo);
                else
                    MainThread.BeginInvokeOnMainThread(() => Launch(reviewInfo));
            }
            catch (System.Exception ex)
            {
                System.Diagnostics.Trace.TraceError($"There was an error launching in-app review. {ex}");

                Fail(ex);
            }
        }

        private void Launch(ReviewInfo reviewInfo)
        {
            try
            {
                var launchTask = _manager.LaunchReviewFlow(_activity, reviewInfo)
                    ?? throw new InvalidOperationException("LaunchReviewFlow returned no task.");

                launchTask.AddOnCompleteListener(new ReviewLaunchListener(_tcs, _throwErrors));
            }
            catch (System.Exception ex)
            {
                System.Diagnostics.Trace.TraceError($"There was an error launching in-app review. {ex}");

                Fail(ex);
            }
        }

        private void Fail(Android.Gms.Tasks.Task task, string message)
        {
            if (task.Exception is not null)
                System.Diagnostics.Trace.TraceError($"{message} {task.Exception}");
            else
                System.Diagnostics.Trace.TraceError(message);

            Fail(task.Exception ?? (System.Exception)new InvalidOperationException(message));
        }

        private void Fail(System.Exception ex)
        {
            if (_throwErrors)
                _tcs.TrySetException(ex);
            else
                _tcs.TrySetResult(false);
        }
    }

    private sealed class ReviewLaunchListener(TaskCompletionSource<bool> tcs, bool throwErrors)
        : Java.Lang.Object, Android.Gms.Tasks.IOnCompleteListener
    {
        private readonly TaskCompletionSource<bool> _tcs = tcs;
        private readonly bool _throwErrors = throwErrors;

        public void OnComplete(Android.Gms.Tasks.Task task)
        {
            if (!task.IsSuccessful)
            {
                if (task.Exception is not null)
                    System.Diagnostics.Trace.TraceError($"In-app review launch failed. {task.Exception}");
                else
                    System.Diagnostics.Trace.TraceError("In-app review launch failed.");

                System.Exception error = task.Exception is not null
                    ? task.Exception
                    : new InvalidOperationException("In-app review launch failed.");

                if (_throwErrors)
                    _tcs.TrySetException(error);
                else
                    _tcs.TrySetResult(false);

                return;
            }

            _tcs.TrySetResult(true);
        }
    }
}