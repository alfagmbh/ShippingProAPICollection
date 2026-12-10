using System.Net;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using ShippingProAPICollection.Models;
using ShippingProAPICollection.Models.Entities;
using ShippingProAPICollection.Models.Error;
using ShippingProAPICollection.RestApi.Controllers;
using ShippingProAPICollection.RestApi.Entities.Error;

namespace ShippingProAPICollection.RestApi.Extensions
{
    /// <summary>
    /// What PushNotificationController does, callable from any host (e.g. a controller of an app using this project as a submodule):
    /// runs the service call and maps its result and exceptions to the same HTTP results as the controller endpoints.
    /// </summary>
    public static class PushNotificationExtension
    {
        private const int ClientClosedRequest = 499;

        // Shared by the services built here, so provider auth tokens stay cached between calls (the RestApi uses its DI cache instead).
        private static readonly MemoryCache Cache = new(new MemoryCacheOptions());

        /// <summary>
        /// For callers without dependency injection: builds the service from <paramref name="settings"/>
        /// (e.g. new ApplicationSettingService(configuration).BuildCollectionSettings(), or built in code).
        /// </summary>
        public static Task<IActionResult> ProcessPushNotification(ShippingProAPICollectionSettings settings, ShippingProviderType type, HttpRequest request, ILogger? logger = null, CancellationToken ct = default) =>
            new ShippingProAPICollectionService(Cache, settings).ProcessPushNotification(type, request, logger ?? NullLogger.Instance, ct);

        /// <summary>
        /// For callers without dependency injection: builds the service from <paramref name="settings"/>.
        /// </summary>
        public static Task<IActionResult> InitializePushNotification(ShippingProAPICollectionSettings settings, ShippingProviderType type, PushInitRequest request, HttpResponse response, ILogger? logger = null, CancellationToken ct = default) =>
            new ShippingProAPICollectionService(Cache, settings).InitializePushNotification(type, request, response, logger ?? NullLogger.Instance, ct);

        /// <summary>
        /// Processes a provider push forwarded exactly as received (method, headers, query and body).
        /// 200 when processed, 203 when the push was received but could not be processed (result status Failed).
        /// </summary>
        public static Task<IActionResult> ProcessPushNotification(this ShippingProAPICollectionService service, ShippingProviderType type, HttpRequest request, ILogger logger, CancellationToken ct) =>
            HandleProcess(
                t => service.ProcessPushNotification(type, request, t),
                result => result.Status == NotificationResultStatus.Failed
                    ? new ObjectResult(result) { StatusCode = StatusCodes.Status203NonAuthoritative }
                    : new OkObjectResult(result),
                request.HttpContext.Response, logger, ct);

        /// <summary>
        /// Sets up push notifications for the provider. 200 when all subscriptions were accepted, 207 when any was rejected.
        /// <paramref name="response"/> receives the WWW-Authenticate header on 401.
        /// </summary>
        public static Task<IActionResult> InitializePushNotification(this ShippingProAPICollectionService service, ShippingProviderType type, PushInitRequest request, HttpResponse response, ILogger logger, CancellationToken ct) =>
            HandleProcess(
                t => service.InitializePushNotification(type, request.HookUri, request.TrackingNumber, t),
                SubscriptionsResult,
                response, logger, ct);

        private static IActionResult SubscriptionsResult(IReadOnlyList<PushSubscriptionInfo> subscriptions) =>
            subscriptions.Any(s => s.Error is not null)
                ? new ObjectResult(subscriptions) { StatusCode = StatusCodes.Status207MultiStatus }
                : new OkObjectResult(subscriptions);

        private static async Task<IActionResult> HandleProcess<T>(Func<CancellationToken, Task<T>> process, Func<T, IActionResult> onSuccess, HttpResponse response, ILogger logger, CancellationToken ct)
        {
            try
            {
                return onSuccess(await process(ct));
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return new StatusCodeResult(ClientClosedRequest);
            }
            catch (UnauthorizedAccessException ex)
            {
                logger.LogWarning(ex, "Unauthorized push notification request.");
                response.Headers.WWWAuthenticate = "Basic";
                return new UnauthorizedResult();
            }
            catch (ShippingProviderErrorCodeException ex)
            {
                // ex.Payload may contain provider responses/credentials, so it is logged by type only and never returned.
                logger.LogWarning(ex, "Provider error while processing push notification request ({ErrorCode}).", ex.ErrorCode);
                return new BadRequestObjectResult(new BadRequestReponse(new ShippingProviderErrorCodeException(ex.ErrorCode, "Provider request failed.", null)));
            }
            catch (InvalidOperationException ex)
            {
                logger.LogWarning(ex, "Invalid operation while processing push notification request.");
                return new BadRequestObjectResult(new BadRequestReponse(new ShippingProviderErrorCodeException(ShippingErrorCode.UNKNOW, "Invalid operation.", null)));
            }
            catch (ArgumentException ex)
            {
                logger.LogWarning(ex, "Invalid argument while processing push notification request.");
                return new UnprocessableEntityObjectResult(new UnprocessableEntityResponse(new List<string> { "Invalid argument provided." }));
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unexpected error while processing push notification request.");
                return new ObjectResult(new InternalServerErrorReponse("An error occurred while processing the request.")) { StatusCode = (int)HttpStatusCode.InternalServerError };
            }
        }
    }
}
