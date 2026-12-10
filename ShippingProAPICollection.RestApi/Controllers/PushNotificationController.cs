using System.Net;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using ShippingProAPICollection.Models;
using ShippingProAPICollection.Models.Entities;
using ShippingProAPICollection.RestApi.Entities.Error;
using ShippingProAPICollection.RestApi.Extensions;

namespace ShippingProAPICollection.RestApi.Controllers
{
    [Route("api/push/notification")]
    [ApiController]
    [EnableCors("External")]
    [ProducesResponseType(typeof(void), (int)HttpStatusCode.OK)]
    [ProducesResponseType(typeof(InternalServerErrorReponse), (int)HttpStatusCode.InternalServerError)]
    [ProducesResponseType(typeof(BadRequestReponse), (int)HttpStatusCode.BadRequest)]
    [ProducesResponseType(typeof(UnprocessableEntityResponse), (int)HttpStatusCode.UnprocessableEntity)]
    public class PushNotificationController(
        ShippingProAPICollectionService shippingProAPICollectionService,
        ILogger<PushNotificationController> logger
                                           ) : ControllerBase
    {
        #region push notification endpoits

        /// <summary>
        /// Receives a provider push. The caller forwards the request exactly as it received it (method, headers, query and body), nothing is bound or built by the caller:
        /// the request is handled here by the type in the route (DHL, GLS or DPD). 200 when processed, 203 when the push was received but could not be processed (result status Failed).
        /// DHL: tracking pushes need the push token header; the handshake pushes are acknowledged with the subscription id, and subscription.validate activates
        /// the subscription (its DHL-API-Hook-Secret header has to be forwarded as received).
        /// </summary>
        [AcceptVerbs("GET", "POST")]
        [Route("{type}")]
        [ProducesResponseType(typeof(ParcelTrackingEventResult), (int)HttpStatusCode.OK)]
        [ProducesResponseType(typeof(ParcelTrackingEventResult), (int)HttpStatusCode.NonAuthoritativeInformation)]
        [ProducesResponseType(typeof(void), (int)HttpStatusCode.Unauthorized)]
        public Task<IActionResult> ProcessPushNotification([FromRoute] ShippingProviderType type, CancellationToken ct) =>
            shippingProAPICollectionService.ProcessPushNotification(type, Request, logger, ct);


        #endregion push notification endpoits

        #region subscribe

        /// <summary>
        /// Sets up push notifications for the provider (auth and subscribe as needed) using the provider settings.
        /// DHL parcels are subscribed when their label is created; TrackingNumber subscribes parcels manually (subject to the same daily limit),
        /// with HookUri overriding the one in the secrets file. Each entry lists its TrackingNumbers; an entry that was not subscribed carries an Error.
        /// The subscriptions are activated when DHL's validation push reaches the push endpoint.
        /// Returns what the provider answered per subscription: 200 when all were accepted, 207 when any was rejected (see the Error of each entry).
        /// ValuesToSave holds provider-issued values (e.g. the GLS WebhookUserId) that have to be stored in the secrets file.
        /// </summary>
        [HttpPost]
        [Route("{type}/ini")]
        [ProducesResponseType(typeof(IReadOnlyList<PushSubscriptionInfo>), (int)HttpStatusCode.OK)]
        [ProducesResponseType(typeof(IReadOnlyList<PushSubscriptionInfo>), StatusCodes.Status207MultiStatus)]
        public Task<IActionResult> Ini([FromRoute] ShippingProviderType type, [FromBody, BindRequired] PushInitRequest request, CancellationToken ct) =>
            shippingProAPICollectionService.InitializePushNotification(type, request, Response, logger, ct);

        #endregion subscribe
    }

    public record PushInitRequest(string HookUri, string[]? TrackingNumber = null);
}