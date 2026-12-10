using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using ShippingProAPICollection.Models;
using ShippingProAPICollection.Models.Entities;
using ShippingProAPICollection.Models.Error;
using ShippingProAPICollection.Provider.DHL;
using ShippingProAPICollection.Provider.DHL.Entities;
using ShippingProAPICollection.Provider.DPD;
using ShippingProAPICollection.Provider.GLS;
using ShippingProAPICollection.Provider.GLS.Entities;
using ShippingProAPICollection.RestApi.Controllers;
using ShippingProAPICollection.RestApi.Entities.Error;
using ShippingProAPICollection.RestApi.Extensions;
using System.Reflection;

namespace ShippingProAPICollection.NUnitTests
{
    [TestFixture]
    public class PushNotificationControllerTests
    {
        private MemoryCache _cache = null!;

        [OneTimeSetUp]
        public void OneTimeSetUp() => _cache = new MemoryCache(new MemoryCacheOptions());

        [OneTimeTearDown]
        public void OneTimeTearDown() => _cache.Dispose();

        #region helpers

        // The service is a concrete class, so it is used for real: with no providers configured every provider lookup
        // fails with an InvalidOperationException.
        private const string GlsPushUser = "gls-push";
        private const string GlsPushPassword = "secret";

        private static string BasicHeader(string user, string password) =>
            "Basic " + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes($"{user}:{password}"));

        private const string DhlPushToken = "token";

        private static readonly Dictionary<string, string> ValidDhlHeaders = new()
        {
            ["Authorization"] = DhlPushToken
        };

        private PushNotificationController CreateController(bool withDpdProvider = false, bool withGlsProvider = false, string? authorization = null, bool withDhlProvider = false, IDictionary<string, string>? headers = null)
        {
            var settings = new ShippingProAPICollectionSettings(new ShippingProAPIShipFromAddress
            {
                Name = "Homer Simpson",
                Street = "Simpsonstreet 1",
                ContactName = "Maggie Simpson",
                CountryIsoA2Code = "DE",
                City = "Springfield",
                Email = "homer@duffbeer.de",
                PostCode = "73479",
                Phone = "123456789"
            });

            if (withDpdProvider)
            {
                settings.AddSettings("DPD", new DPDSettings
                {
                    ApiDomain = "ws-stage",
                    APILanguage = "de_DE",
                    DepotNumber = "0191",
                    Username = "sandboxdpd",
                    Password = "xMmshh1",
                    PushNotificationSettings = new DPDPushNotificationSettings
                    {
                        IsActive = false,
                        
                    }
                });

            }

            if (withDhlProvider)
            {
                settings.AddSettings("DHL", new DHLSettings
                {
                    ApiDomain = "sandbox",
                    NationalAccountNumber = "33333333330102",
                    InternationalAccountNumber = "33333333335301",
                    Username = "user",
                    Password = "password",
                    LabelPrintFormat = "910-300-410",
                    DHLShipmentProfile = "STANDARD_GRUPPENPROFIL",
                    APIKey = "key",
                    APILanguage = "de-DE",
                    PushNotificationSettings = new DHLPushNotificationSettings
                    {
                        ApiDomain = "sandbox",
                        APIKey = "key",
                        APILanguage = "de-DE",
                        Format = "Default",
                        AuthenticationHeader = "Authorization",
                        AuthenticationToken = DhlPushToken,
                        HookUri = "https://example.com/hook",
                        Subscriptions = []
                    }
                });
            }

            if (withGlsProvider)
            {
                settings.AddSettings("GLS", new GLSSettings
                {
                    ApiDomain = "https://example.com",
                    Username = "user",
                    Password = "password",
                    ApplicationID = "app",
                    ApplicationSecret = "app-secret",
                    ContactID = "contact",
                   PushNotificationSettings = new GLSPushNotificationSettings
                   {
                       ApiDomain = "https://example.com",
                       ContactID = "contact",
                       WebhookName = "webhook",
                       WebhookUserId = "webhook-user",
                       IsActive = false,
                       PortalPassword = "password",
                       PortalUsername = "user",
                       WebhookUsername = GlsPushUser,
                       WebhookPassword = GlsPushPassword
                   }
                });
            }

            
            var service = new ShippingProAPICollectionService(_cache, settings);

            var httpContext = new DefaultHttpContext();
            if (authorization != null)
                httpContext.Request.Headers.Authorization = authorization;
            foreach (var header in headers ?? new Dictionary<string, string>())
                httpContext.Request.Headers[header.Key] = header.Value;

            return new PushNotificationController(service, NullLogger<PushNotificationController>.Instance)
            {
                ControllerContext = new ControllerContext { HttpContext = httpContext }
            };
        }

        private static Task<IActionResult> InvokeHandleProcess(
            PushNotificationController controller,
            Func<CancellationToken, Task> process,
            CancellationToken ct = default,
            Func<IActionResult>? onSuccess = null)
        {
            var method = typeof(PushNotificationExtension).GetMethod("HandleProcess", BindingFlags.Static | BindingFlags.NonPublic)!.MakeGenericMethod(typeof(object));
            Func<CancellationToken, Task<object>> processWithResult = async t => { await process(t); return null!; };
            Func<object, IActionResult> onSuccessWithResult = _ => onSuccess?.Invoke() ?? new OkResult();
            return (Task<IActionResult>)method.Invoke(null, new object?[] { processWithResult, onSuccessWithResult, controller.Response, NullLogger.Instance, ct })!;
        }

        private static Dictionary<string, string?> ValidDpdValues() => new()
        {
            ["pushid"] = "push-1",
            ["pnr"] = "01905123456789",
            ["status"] = "delivery_customer"
        };

        private static GLSWebhookSubscriberRequest GlsSubscriberRequest(string hookUri) => new()
        {
            WebhookUserId = "webhook-user",
            CustomerId = "customer",
            ContactId = "contact",
            PortalUsername = "user",
            PortalPassword = "password",
            HookUri = hookUri
        };

        private static void AssertBadRequest(IActionResult result, ShippingErrorCode expectedCode, string expectedMessage)
        {
            Assert.That(result, Is.InstanceOf<BadRequestObjectResult>());
            var body = (BadRequestReponse)((BadRequestObjectResult)result).Value!;
            Assert.That(body.ProviderException.ErrorCode, Is.EqualTo(expectedCode));
            Assert.That(body.ProviderException.Message, Is.EqualTo(expectedMessage));
            Assert.That(body.ProviderException.Payload, Is.Null);
        }

        private static ParcelTrackingEventResult AssertOkWithResult(IActionResult result)
        {
            Assert.That(result, Is.InstanceOf<OkObjectResult>());
            return (ParcelTrackingEventResult)((OkObjectResult)result).Value!;
        }

        private static void AssertNonAuthoritativeFailed(IActionResult result)
        {
            Assert.That(result, Is.InstanceOf<ObjectResult>());
            Assert.That(((ObjectResult)result).StatusCode, Is.EqualTo(StatusCodes.Status203NonAuthoritative));
            var body = (ParcelTrackingEventResult)((ObjectResult)result).Value!;
            Assert.That(body.Status, Is.EqualTo(NotificationResultStatus.Failed));
        }

        private static DHLParcelStatusChangeNotification DhlNotification(string json) =>
            Newtonsoft.Json.JsonConvert.DeserializeObject<DHLParcelStatusChangeNotification>(json)!;

        private static void AssertUnprocessable(IActionResult result)
        {
            Assert.That(result, Is.InstanceOf<UnprocessableEntityObjectResult>());
            var body = (UnprocessableEntityResponse)((UnprocessableEntityObjectResult)result).Value!;
            Assert.That(body.ErrorMessages, Is.EqualTo(new[] { "Invalid argument provided." }));
        }

        private static void AssertInternalServerError(IActionResult result)
        {
            Assert.That(result, Is.InstanceOf<ObjectResult>());
            var objectResult = (ObjectResult)result;
            Assert.That(objectResult.StatusCode, Is.EqualTo(StatusCodes.Status500InternalServerError));
            var body = (InternalServerErrorReponse)objectResult.Value!;
            Assert.That(body.ErrorMessages, Is.EqualTo("An error occurred while processing the request."));
        }

        #endregion helpers

        #region push notification endpoints

        [Test]
        public async Task GLSPush_WithoutGlsProvider_ReturnsBadRequest()
        {
            var result = await CreateController(authorization: BasicHeader(GlsPushUser, GlsPushPassword))
                .ProcessPushNotification(ShippingProviderType.GLS, new GLSParcelStatusChangeNotification(), CancellationToken.None);

            AssertBadRequest(result, ShippingErrorCode.UNKNOW, "Invalid operation.");
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("Bearer token")]
        [TestCase("Basic !!!not-base64!!!")]
        public async Task GLSPush_WithMissingOrMalformedAuthorization_ReturnsUnauthorized(string? authorization)
        {
            var controller = CreateController(withGlsProvider: true, authorization: authorization);

            var result = await controller.ProcessPushNotification(ShippingProviderType.GLS, new GLSParcelStatusChangeNotification(), CancellationToken.None);

            Assert.That(result, Is.InstanceOf<UnauthorizedResult>());
            Assert.That(controller.Response.Headers.WWWAuthenticate.ToString(), Is.EqualTo("Basic"));
        }

        [Test]
        public async Task GLSPush_WithWrongCredentials_ReturnsUnauthorized()
        {
            var result = await CreateController(withGlsProvider: true, authorization: BasicHeader(GlsPushUser, "wrong"))
                .ProcessPushNotification(ShippingProviderType.GLS, new GLSParcelStatusChangeNotification(), CancellationToken.None);

            Assert.That(result, Is.InstanceOf<UnauthorizedResult>());
        }

        [Test]
        public async Task GLSPush_WithValidCredentials_ReturnsOk()
        {
            var notification = new GLSParcelStatusChangeNotification { ParcelId = "1", ParcelStatus = "DELIVERED" };

            var result = await CreateController(withGlsProvider: true, authorization: BasicHeader(GlsPushUser, GlsPushPassword))
                .ProcessPushNotification(ShippingProviderType.GLS, notification, CancellationToken.None);

            var body = AssertOkWithResult(result);
            Assert.That(body.Status, Is.EqualTo(NotificationResultStatus.Success));
            Assert.That(body.TrackingEvent!.Single().ParcelNumber, Is.EqualTo("1"));
        }

        [Test]
        public async Task GLSPush_AuthorizationHeaderInPayload_IsIgnored()
        {
            // The header is a per-request value; a payload must not be able to bring its own.
            var payload = $"{{\"parcelId\":\"1\",\"parcelStatus\":\"DELIVERED\",\"AuthorizationHeader\":\"{BasicHeader(GlsPushUser, GlsPushPassword)}\"}}";

            var result = await CreateController(withGlsProvider: true)
                .ProcessPushNotification(ShippingProviderType.GLS, payload, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<UnauthorizedResult>());
        }

        // The tests below send the push as JSON text, the way the caller forwards the request it received (see PushRequestExtensions).
        [Test]
        public async Task DHLPush_ReadyWithoutAnyHeaders_IsAcknowledged()
        {
            // DHL sends the push token only with tracking pushes, not with the handshake.
            var body = Newtonsoft.Json.Linq.JObject.Parse(
                "{\"self\":\"https://api-eu.dhl.com/tracking/push/v1/subscription/0e2121f5-8863-4573-a48b-2b8d614befa5\",\"scope\":\"subscription.ready\"}");

            var result = await CreateController(withDhlProvider: true).ProcessPushNotification(ShippingProviderType.DHL, body, CancellationToken.None);

            var answer = AssertOkWithResult(result);
            Assert.That(answer.Subscription!.SubscriptionId, Is.EqualTo("0e2121f5-8863-4573-a48b-2b8d614befa5"));
        }

        private const string ValidatePush = "{\"format\":\"Default\",\"self\":\"https://api-eu.dhl.com/tracking/push/v1/subscription/0e2121f5-8863-4573-a48b-2b8d614befa5\"," +
            "\"scope\":\"subscription.validate\",\"expires\":\"2026-11-10T13:59:00Z\",\"secret\":\"secret\",\"note\":\"Subscription validation token provided\"}";

        // The checks of the validation push come before the call to DHL that activates the subscription, so these tests need no network.
        [TestCase(null)]
        [TestCase("other")]
        public async Task DHLPush_ValidateWithMissingOrDifferentHookSecretHeader_ReturnsUnauthorized(string? headerSecret)
        {
            var headers = headerSecret is null ? null : new Dictionary<string, string> { ["dhL-API-Hook-Secret"] = headerSecret };

            var result = await CreateController(withDhlProvider: true, headers: headers).ProcessPushNotification(ShippingProviderType.DHL, ValidatePush, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<UnauthorizedResult>());
        }

        [TestCase("not-a-link", "secret")]
        [TestCase("https://api-eu.dhl.com/tracking/push/v1/subscription/id", "")]
        public async Task DHLPush_ValidateWithInvalidSelfOrSecret_ReturnsUnprocessableEntity(string self, string secret)
        {
            var push = $"{{\"scope\":\"subscription.validate\",\"self\":\"{self}\",\"secret\":\"{secret}\"}}";
            var headers = new Dictionary<string, string> { ["DHL-API-Hook-Secret"] = secret };

            var result = await CreateController(withDhlProvider: true, headers: headers).ProcessPushNotification(ShippingProviderType.DHL, push, CancellationToken.None);

            // An empty secret can never match the header, so that case is unauthorized; a secret that matches with an unusable link is unprocessable.
            if (secret.Length == 0)
                Assert.That(result, Is.InstanceOf<UnauthorizedResult>());
            else
                AssertUnprocessable(result);
        }

        [TestCase(ShippingProviderType.DHL)]
        [TestCase(ShippingProviderType.GLS)]
        [TestCase(ShippingProviderType.DPD)]
        public async Task Push_WithBodyThatIsNotJson_ReturnsBadRequest(ShippingProviderType type)
        {
            var result = await CreateController(withDhlProvider: true, withGlsProvider: true, withDpdProvider: true, headers: ValidDhlHeaders)
                .ProcessPushNotification(type, "this is not json", CancellationToken.None);

            AssertBadRequest(result, ShippingErrorCode.UNKNOW, "Invalid operation.");
        }

        [Test]
        public async Task Push_WithUnknownType_ReturnsBadRequest()
        {
            var result = await CreateController(withDhlProvider: true).ProcessPushNotification(ShippingProviderType.TRANSOFLEX, "{}", CancellationToken.None);

            AssertBadRequest(result, ShippingErrorCode.UNKNOW, "Invalid operation.");
        }

        [Test]
        public async Task DHLPush_AsJObject_WithShipment_ReturnsTrackingEvent()
        {
            var body = Newtonsoft.Json.Linq.JObject.Parse(
                "{\"scope\":\"subscription.push\",\"shipments\":[{\"id\":\"1234567890\",\"status\":{\"statusCode\":\"delivered\"}}]}");

            var result = await CreateController(withDhlProvider: true, headers: ValidDhlHeaders).ProcessPushNotification(ShippingProviderType.DHL, body, CancellationToken.None);

            Assert.That(AssertOkWithResult(result).TrackingEvent!.Single().ParcelNumber, Is.EqualTo("1234567890"));
        }

        [Test]
        public async Task GLSPush_AsJObject_ReturnsTrackingEvent()
        {
            var body = Newtonsoft.Json.Linq.JObject.FromObject(new GLSParcelStatusChangeNotification { ParcelId = "1", ParcelStatus = "DELIVERED" });

            var result = await CreateController(withGlsProvider: true, authorization: BasicHeader(GlsPushUser, GlsPushPassword))
                .ProcessPushNotification(ShippingProviderType.GLS, body, CancellationToken.None);

            Assert.That(AssertOkWithResult(result).TrackingEvent!.Single().ParcelNumber, Is.EqualTo("1"));
        }

        [Test]
        public async Task DPDPush_AsJObject_ReturnsOk()
        {
            var body = Newtonsoft.Json.Linq.JObject.FromObject(ValidDpdValues());

            var result = await CreateController(withDpdProvider: true).ProcessPushNotification(ShippingProviderType.DPD, body, CancellationToken.None);

            Assert.That(AssertOkWithResult(result).Status, Is.EqualTo(NotificationResultStatus.Success));
        }

        [Test]
        public async Task DHLPush_WithJsonThatDoesNotFitTheNotification_ReturnsBadRequest()
        {
            var body = Newtonsoft.Json.Linq.JObject.Parse("{\"shipments\":\"not-a-list\"}");

            var result = await CreateController(withDhlProvider: true, headers: ValidDhlHeaders).ProcessPushNotification(ShippingProviderType.DHL, body, CancellationToken.None);

            AssertBadRequest(result, ShippingErrorCode.UNKNOW, "Invalid operation.");
        }

        [Test]
        public async Task DHLPush_WithValidShipment_ReturnsOk()
        {
            var notification = new DHLParcelStatusChangeNotification
            {
                Shipments = [new DHLPushShipment { Id = "1234567890", Status = new DHLPushStatus { StatusCode = "delivered" } }]
            };

            var result = await CreateController(withDhlProvider: true, headers: ValidDhlHeaders).ProcessPushNotification(ShippingProviderType.DHL, notification, CancellationToken.None);

            var body = AssertOkWithResult(result);
            Assert.That(body.Status, Is.EqualTo(NotificationResultStatus.Success));
            Assert.That(body.TrackingEvent!.Single().ParcelNumber, Is.EqualTo("1234567890"));
            Assert.That(body.Subscription, Is.Null);
        }

        [Test]
        public async Task DHLPush_WithReadyScope_IsAcknowledgedWithoutSecret()
        {
            var notification = DhlNotification("{\"scope\":\"subscription.ready\",\"self\":\"https://api-test.dhl.com/tracking/push/v1/subscription/1\",\"expires\":\"2027-02-15T08:42:00Z\"}");

            var result = await CreateController(withDhlProvider: true, headers: ValidDhlHeaders).ProcessPushNotification(ShippingProviderType.DHL, notification, CancellationToken.None);

            var body = AssertOkWithResult(result);
            Assert.Multiple(() =>
            {
                Assert.That(body.TrackingEvent, Is.Null);
                Assert.That(body.Subscription!.Scope, Is.EqualTo("subscription.ready"));
                Assert.That(body.Subscription.SubscriptionId, Is.EqualTo("1"));
                Assert.That(body.Subscription.Secret, Is.Null);
                Assert.That(body.Subscription.Expires, Is.EqualTo("2027-02-15T08:42:00Z"));
            });
        }

        [Test]
        public async Task DHLPush_WithInvalidShipments_Returns203WithFailedResult()
        {
            var result = await CreateController(withDhlProvider: true, headers: ValidDhlHeaders)
                .ProcessPushNotification(ShippingProviderType.DHL, new DHLParcelStatusChangeNotification { Shipments = [] }, CancellationToken.None);

            AssertNonAuthoritativeFailed(result);
        }

        [Test]
        public async Task DHLPush_WithoutCredentials_ReturnsUnauthorized()
        {
            var notification = new DHLParcelStatusChangeNotification
            {
                Shipments = [new DHLPushShipment { Id = "1234567890", Status = new DHLPushStatus { StatusCode = "delivered" } }]
            };

            var result = await CreateController(withDhlProvider: true).ProcessPushNotification(ShippingProviderType.DHL, notification, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<UnauthorizedResult>());
        }

        [TestCase("Authorization", "wrong")]
        [TestCase("X-Other", DhlPushToken)]
        public async Task DHLPush_WithWrongOrMissingHeader_ReturnsUnauthorized(string name, string value)
        {
            var headers = new Dictionary<string, string> { [name] = value };

            var result = await CreateController(withDhlProvider: true, headers: headers)
                .ProcessPushNotification(ShippingProviderType.DHL, new DHLParcelStatusChangeNotification { Shipments = [] }, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<UnauthorizedResult>());
        }

        [Test]
        public async Task DHLPush_HeadersInPayload_AreIgnored()
        {
            var payload = "{\"RequestHeaders\":{\"Authorization\":\"token\"},\"shipments\":[]}";

            var result = await CreateController(withDhlProvider: true)
                .ProcessPushNotification(ShippingProviderType.DHL, payload, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<UnauthorizedResult>());
        }

        [Test]
        public async Task DHLPush_WithoutDhlProvider_ReturnsBadRequest()
        {
            var notification = new DHLParcelStatusChangeNotification { Shipments = new List<DHLPushShipment>() };

            var result = await CreateController().ProcessPushNotification(ShippingProviderType.DHL, notification, CancellationToken.None);

            AssertBadRequest(result, ShippingErrorCode.UNKNOW, "Invalid operation.");
        }

        [Test]
        public async Task DPDPush_WithKeyValueDictionary_ReturnsOk()
        {
            var result = await CreateController(withDpdProvider: true)
                .ProcessPushNotification(ShippingProviderType.DPD, ValidDpdValues(), CancellationToken.None);

            var body = AssertOkWithResult(result);
            Assert.That(body.Status, Is.EqualTo(NotificationResultStatus.Success));
            Assert.That(body.TrackingEvent!.Single().ParcelNumber, Is.EqualTo("01905123456789"));
        }

        [Test]
        public async Task DPDPush_WithoutDpdProvider_ReturnsBadRequest()
        {
            var result = await CreateController()
                .ProcessPushNotification(ShippingProviderType.DPD, ValidDpdValues(), CancellationToken.None);

            AssertBadRequest(result, ShippingErrorCode.UNKNOW, "Invalid operation.");
        }

        [Test]
        public async Task DPDPush_WithJsonBodyThatIsNoObjectOfStrings_ReturnsBadRequest()
        {
            var result = await CreateController(withDpdProvider: true)
                .ProcessPushNotification(ShippingProviderType.DPD, "[1, 2]", CancellationToken.None);

            AssertBadRequest(result, ShippingErrorCode.UNKNOW, "Invalid operation.");
        }

        [TestCase("pnr")]
        [TestCase("status")]
        public async Task DPDPush_WithMissingKeys_Returns203WithFailedResult(string missingKey)
        {
            // An incomplete payload is only a failed result, not an exception (4xx only on exceptions): 203 with the result.
            var values = ValidDpdValues();
            values.Remove(missingKey);

            var result = await CreateController(withDpdProvider: true)
                .ProcessPushNotification(ShippingProviderType.DPD, values, CancellationToken.None);

            AssertNonAuthoritativeFailed(result);
        }

        [Test]
        public async Task PushNotification_WithUnsupportedProvider_ReturnsBadRequest()
        {
            var result = await CreateController().ProcessPushNotification(ShippingProviderType.TRANSOFLEX, new object(), CancellationToken.None);

            AssertBadRequest(result, ShippingErrorCode.UNKNOW, "Invalid operation.");
        }

        #endregion push notification endpoints

        #region subscribe endpoints

        [TestCase(ShippingProviderType.DHL, "http://example.com/hook")]
        [TestCase(ShippingProviderType.DHL, "not-a-url")]
        [TestCase(ShippingProviderType.DHL, "")]
        [TestCase(ShippingProviderType.GLS, "http://example.com/hook")]
        [TestCase(ShippingProviderType.GLS, "not-a-url")]
        [TestCase(ShippingProviderType.GLS, "")]
        [TestCase(ShippingProviderType.DPD, "http://example.com/hook")]
        public async Task Ini_WithNonHttpsHookUri_ReturnsUnprocessableEntity(ShippingProviderType type, string hookUri)
        {
            var result = await CreateController().Ini(type, new PushInitRequest(hookUri), CancellationToken.None);

            AssertUnprocessable(result);
        }

        [TestCase(ShippingProviderType.GLS)]
        [TestCase(ShippingProviderType.TRANSOFLEX)]
        [TestCase(ShippingProviderType.CUSTOM)]
        public async Task Ini_WithoutProvider_ReturnsBadRequest(ShippingProviderType type)
        {
            var result = await CreateController().Ini(type, new PushInitRequest("https://example.com/hook"), CancellationToken.None);

            AssertBadRequest(result, ShippingErrorCode.UNKNOW, "Invalid operation.");
        }

        [Test]
        public async Task Ini_ForDpd_ReturnsEmptyOk()
        {
            var result = await CreateController().Ini(ShippingProviderType.DPD, new PushInitRequest("https://example.com/hook"), CancellationToken.None);

            Assert.That(result, Is.InstanceOf<OkObjectResult>());
            Assert.That(((OkObjectResult)result).Value, Is.Empty);
        }

        [Test]
        public async Task Ini_ForGlsWithoutPortalSettings_ReturnsBadRequest()
        {
            var result = await CreateController(withGlsProvider: true)
                .Ini(ShippingProviderType.GLS, new PushInitRequest("https://example.com/hook"), CancellationToken.None);

            AssertBadRequest(result, ShippingErrorCode.UNKNOW, "Invalid operation.");
        }

        [Test]
        public void GLSSubscriberRequest_Serialization_MatchesCookbookFieldNames()
        {
            var json = Newtonsoft.Json.Linq.JObject.Parse(
                Newtonsoft.Json.JsonConvert.SerializeObject(GlsSubscriberRequest("https://example.com/hook")));

            Assert.Multiple(() =>
            {
                Assert.That(json["id"]?.ToString(), Is.EqualTo("webhook-user"));
                Assert.That(json["webhookUrl"]?.ToString(), Is.EqualTo("https://example.com/hook"));
                Assert.That(json["customerId"]?.ToString(), Is.EqualTo("customer"));
                Assert.That(json["contactId"]?.ToString(), Is.EqualTo("contact"));
                Assert.That(json["portalUsername"]?.ToString(), Is.EqualTo("user"));
                Assert.That(json["portalPassword"]?.ToString(), Is.EqualTo("password"));
                Assert.That(json.ContainsKey("hookUri"), Is.False);
            });
        }

        [Test]
        public void DHLSubscriptionRequest_Body_UsesSpecWireValues()
        {
            var settings = new DHLPushNotificationSettings
            {
                ApiDomain = "sandbox",
                APIKey = "key",
                APILanguage = "de-DE",
                Format = "Default",
                AuthenticationHeader = "ApiKey",
                AuthenticationToken = "token",
                HookUri = "https://example.com/hook",
                Subscriptions = []
            };
            var subscription = new DHLPushSubscription
            {
                Service = DHLServiceDivisionTypes.ParcelDe,
                Events = [DHLNotificationEventTypes.PreTransit, DHLNotificationEventTypes.Delivered]
            };

            var json = Newtonsoft.Json.Linq.JObject.Parse(DHLShipmentService.BuildSubscriptionRequestJson(settings, subscription, ["1234567890", "0987654321"], "https://example.com/hook"));

            Assert.Multiple(() =>
            {
                Assert.That(json["type"]?.ToString(), Is.EqualTo("Shipment"));
                Assert.That(json["shipmentIDs"]!.Select(e => e.ToString()), Is.EqualTo(new[] { "1234567890", "0987654321" }));
                Assert.That(json["accountID"], Is.Null);
                Assert.That(json["format"]?.ToString(), Is.EqualTo("Default"));
                Assert.That(json["service"]?.ToString(), Is.EqualTo("parcel-de"));
                Assert.That(json["events"]!.Select(e => e.ToString()), Is.EqualTo(new[] { "pre-transit", "delivered" }));
                Assert.That(json["hook"]!["uri"]?.ToString(), Is.EqualTo("https://example.com/hook"));
                Assert.That(json["hook"]!["authentication"]!["type"]?.ToString(), Is.EqualTo("ApiKeyAuthentication"));
                Assert.That(json["hook"]!["authentication"]!["header"]?.ToString(), Is.EqualTo("ApiKey"));
                Assert.That(json["hook"]!["authentication"]!["token"]?.ToString(), Is.EqualTo("token"));
                Assert.That(json["hook"]!["headers"], Is.Null);
            });
        }

        [Test]
        public async Task Ini_ForDhl_ReturnsEmptyOk()
        {
            // DHL parcels are subscribed when their label is created, there is nothing to set up here.
            var result = await CreateController().Ini(ShippingProviderType.DHL, new PushInitRequest("https://example.com/hook"), CancellationToken.None);

            Assert.That(result, Is.InstanceOf<OkObjectResult>());
            Assert.That(((OkObjectResult)result).Value, Is.Empty);
        }

        [Test]
        public async Task Ini_ForDhlWithTrackingNumbers_WithoutProvider_ReturnsBadRequest()
        {
            var result = await CreateController().Ini(ShippingProviderType.DHL, new PushInitRequest("https://example.com/hook", ["1234567890"]), CancellationToken.None);

            AssertBadRequest(result, ShippingErrorCode.UNKNOW, "Invalid operation.");
        }

        [Test]
        public async Task Ini_ForDhlWithTrackingNumbers_WithoutActiveSubscriptions_ReturnsBadRequest()
        {
            // The test provider has no subscription entries, so the settings are rejected before DHL is called.
            var result = await CreateController(withDhlProvider: true)
                .Ini(ShippingProviderType.DHL, new PushInitRequest("https://example.com/hook", ["1234567890"]), CancellationToken.None);

            AssertBadRequest(result, ShippingErrorCode.UNKNOW, "Invalid operation.");
        }

        [Test]
        public void DHLPushSubscription_IsActiveByDefault_AndHonorsExplicitFalse()
        {
            Assert.That(new DHLPushSubscription { Service = DHLServiceDivisionTypes.ParcelDe, Events = [] }.IsActive, Is.True);
            Assert.That(new DHLPushSubscription { Service = DHLServiceDivisionTypes.ParcelDe, Events = [], IsActive = false }.IsActive, Is.False);

            // A config that never sets IsActive keeps subscribing.
            var fromConfig = Newtonsoft.Json.JsonConvert.DeserializeObject<DHLPushSubscription>("{\"Service\":\"parcel-de\",\"Events\":[\"transit\"]}")!;
            Assert.That(fromConfig.IsActive, Is.True);
        }

        [Test]
        public void DHLSubscribeToPushNotification_WithOnlyInactiveSubscriptions_Throws()
        {
            var settings = new DHLSettings
            {
                ApiDomain = "sandbox",
                NationalAccountNumber = "1",
                InternationalAccountNumber = "2",
                Username = "user",
                Password = "password",
                LabelPrintFormat = "910-300-410",
                DHLShipmentProfile = "STANDARD_GRUPPENPROFIL",
                APIKey = "key",
                APILanguage = "de-DE",
                PushNotificationSettings = new DHLPushNotificationSettings
                {
                    ApiDomain = "sandbox",
                    APIKey = "key",
                    APILanguage = "de-DE",
                    Format = "Default",
                    AuthenticationHeader = "Authorization",
                    AuthenticationToken = DhlPushToken,
                    HookUri = "https://example.com/hook",
                    Subscriptions = [new DHLPushSubscription { Service = DHLServiceDivisionTypes.ParcelDe, Events = [DHLNotificationEventTypes.Transit], IsActive = false }]
                }
            };
            var service = new DHLShipmentService(new ShippingProAPIShipFromAddress { Name = "n", Street = "s", ContactName = "c", CountryIsoA2Code = "DE", City = "c", Email = "e@e.de", PostCode = "1", Phone = "1" }, settings);

            Assert.ThrowsAsync<InvalidOperationException>(() => service.SubscribeToPushNotification(["1234567890"]));
        }

        [Test]
        public void DHLSubscriptionResponse_OnCreated_ReturnsIdAndExpiry()
        {
            // Example subscriptionCreate of the UTAPI spec.
            var info = DHLShipmentService.ParseSubscriptionResponse(DHLServiceDivisionTypes.ParcelDe, 201, true,
                "{\"self\":\"https://api-test.dhl.com/tracking/push/v1/subscription/016bb50b-7f1c-4aa4-8486-7f2f2e213a7c\"," +
                "\"scope\":\"subscription.create\",\"expires\":\"2026-08-24T08:12:00Z\",\"note\":\"Subscription request created\"}");

            Assert.Multiple(() =>
            {
                Assert.That(info.Service, Is.EqualTo("ParcelDe"));
                Assert.That(info.SubscriptionId, Is.EqualTo("016bb50b-7f1c-4aa4-8486-7f2f2e213a7c"));
                Assert.That(info.Scope, Is.EqualTo("subscription.create"));
                Assert.That(info.Expires, Is.EqualTo("2026-08-24T08:12:00Z"));
                Assert.That(info.Error, Is.Null);
            });
        }

        [TestCase(400, "{\"detail\":\"Invalid hook\",\"status\":400}", "HTTP 400: Invalid hook")]
        [TestCase(401, "not json", "HTTP 401")]
        [TestCase(500, null, "HTTP 500")]
        public void DHLSubscriptionResponse_OnRejection_ReturnsOnlyStatusAndDetail(int status, string? content, string expectedError)
        {
            var info = DHLShipmentService.ParseSubscriptionResponse(DHLServiceDivisionTypes.ParcelDe, status, false, content);

            Assert.That(info.Error, Is.EqualTo(expectedError));
            Assert.That(info.SubscriptionId, Is.Null);
        }

        [Test]
        public async Task ExtensionWithSettings_WithoutDI_BuildsServiceAndMapsResult()
        {
            var settings = new ShippingProAPICollectionSettings(new ShippingProAPIShipFromAddress
            {
                Name = "Homer Simpson", Street = "Simpsonstreet 1", ContactName = "Maggie Simpson", CountryIsoA2Code = "DE",
                City = "Springfield", Email = "homer@duffbeer.de", PostCode = "73479", Phone = "123456789"
            });
            var request = new DefaultHttpContext().Request;

            // No DHL provider configured: the provider lookup fails and is mapped to 400 like the controller does.
            var result = await PushNotificationExtension.ProcessPushNotification(settings, ShippingProviderType.DHL, request);

            Assert.That(result, Is.InstanceOf<BadRequestObjectResult>());
        }

        [Test]
        public void SubscriptionsResult_AllAccepted_Returns200_AnyRejected_Returns207()
        {
            var method = typeof(PushNotificationExtension).GetMethod("SubscriptionsResult", BindingFlags.Static | BindingFlags.NonPublic)!;
            var ok = new PushSubscriptionInfo { SubscriptionId = "1" };
            var rejected = new PushSubscriptionInfo { Error = "HTTP 400" };

            var allAccepted = (IActionResult)method.Invoke(null, new object[] { new List<PushSubscriptionInfo> { ok } })!;
            var mixed = (IActionResult)method.Invoke(null, new object[] { new List<PushSubscriptionInfo> { ok, rejected } })!;

            Assert.That(allAccepted, Is.InstanceOf<OkObjectResult>());
            Assert.That(mixed, Is.InstanceOf<ObjectResult>());
            Assert.That(((ObjectResult)mixed).StatusCode, Is.EqualTo(StatusCodes.Status207MultiStatus));
            Assert.That(((ObjectResult)mixed).Value, Has.Count.EqualTo(2));
        }

        [Test]
        public void GLSPushInitResult_OnSuccess_ReturnsWebhookUserIdToSave()
        {
            var info = GLSShipmentService.BuildPushInitResult("user-id", null, new ());

            Assert.That(info.Service, Is.EqualTo("GLS"));
            Assert.That(info.Error, Is.Null);
            Assert.That(info.ValuesToSave, Is.EqualTo(new Dictionary<string, string> { ["WebhookUserId"] = "user-id" }));
        }

        [Test]
        public void GLSPushInitResult_OnRejectedStep_KeepsWebhookUserIdAndHidesResponse()
        {
            var info = GLSShipmentService.BuildPushInitResult("user-id", "subscription",  new());

            Assert.That(info.Error, Is.EqualTo("GLS rejected the subscription request."));
            Assert.That(info.ValuesToSave!["WebhookUserId"], Is.EqualTo("user-id"));
        }

        #endregion subscribe endpoints

        #region HandleProcess error mapping

        [Test]
        public async Task HandleProcess_OnSuccess_ReturnsOk()
        {
            var result = await InvokeHandleProcess(CreateController(), _ => Task.CompletedTask);

            Assert.That(result, Is.InstanceOf<OkResult>());
        }

        [Test]
        public async Task HandleProcess_OnSuccessWithCallback_ReturnsCallbackResult()
        {
            var expected = new ContentResult { Content = "<ack/>", ContentType = "application/xml", StatusCode = StatusCodes.Status200OK };

            var result = await InvokeHandleProcess(CreateController(), _ => Task.CompletedTask, onSuccess: () => expected);

            Assert.That(result, Is.SameAs(expected));
        }

        [Test]
        public async Task HandleProcess_PassesCancellationTokenToProcess()
        {
            using var cts = new CancellationTokenSource();
            CancellationToken received = default;

            await InvokeHandleProcess(CreateController(), t => { received = t; return Task.CompletedTask; }, cts.Token);

            Assert.That(received, Is.EqualTo(cts.Token));
        }

        [Test]
        public async Task HandleProcess_WhenClientCancelled_Returns499()
        {
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            var result = await InvokeHandleProcess(CreateController(), t => Task.FromCanceled(t), cts.Token);

            Assert.That(result, Is.InstanceOf<StatusCodeResult>());
            Assert.That(((StatusCodeResult)result).StatusCode, Is.EqualTo(499));
        }

        [Test]
        public async Task HandleProcess_WhenOperationCancelledButClientStillConnected_Returns500()
        {
            var result = await InvokeHandleProcess(CreateController(), _ => throw new OperationCanceledException("provider timeout"));

            AssertInternalServerError(result);
        }

        [Test]
        public async Task HandleProcess_OnProviderError_ReturnsBadRequestKeepingErrorCodeAndHidingDetails()
        {
            var ex = new ShippingProviderErrorCodeException(ShippingErrorCode.UNAUTHORIZED, "secret provider message", new { Password = "secret" });

            var result = await InvokeHandleProcess(CreateController(), _ => throw ex);

            AssertBadRequest(result, ShippingErrorCode.UNAUTHORIZED, "Provider request failed.");
        }

        [Test]
        public async Task HandleProcess_OnInvalidOperation_ReturnsBadRequest()
        {
            var result = await InvokeHandleProcess(CreateController(), _ => throw new InvalidOperationException("internal detail"));

            AssertBadRequest(result, ShippingErrorCode.UNKNOW, "Invalid operation.");
        }

        [Test]
        public async Task HandleProcess_OnArgumentException_ReturnsUnprocessableEntity()
        {
            var result = await InvokeHandleProcess(CreateController(), _ => throw new ArgumentException("internal detail"));

            AssertUnprocessable(result);
        }

        [Test]
        public async Task HandleProcess_OnUnexpectedException_ReturnsInternalServerErrorWithoutLeakingDetails()
        {
            var result = await InvokeHandleProcess(CreateController(), _ => throw new Exception("internal detail"));

            AssertInternalServerError(result);
            var body = (InternalServerErrorReponse)((ObjectResult)result).Value!;
            Assert.That(body.ErrorMessages, Does.Not.Contain("internal detail"));
        }

        [Test]
        public async Task HandleProcess_OnUnauthorizedAccess_ReturnsUnauthorizedWithChallenge()
        {
            var controller = CreateController();

            var result = await InvokeHandleProcess(controller, _ => throw new UnauthorizedAccessException("internal detail"));

            Assert.That(result, Is.InstanceOf<UnauthorizedResult>());
            Assert.That(controller.Response.Headers.WWWAuthenticate.ToString(), Is.EqualTo("Basic"));
        }

        #endregion HandleProcess error mapping

        #region GLS push authorization

        private static GLSPushNotificationSettings GlsPushSettings(string username = GlsPushUser, string password = GlsPushPassword) => new()
        {
            ApiDomain = "https://example.com",
            ContactID = "contact",
            WebhookName = "webhook",
            WebhookUserId = "webhook-user",
            WebhookUsername = username,
            WebhookPassword = password,
            PortalPassword = "portal-password",
            PortalUsername = "portal-username"
        };

        [Test]
        public void GLSPushSettings_WithMatchingBasicHeader_IsValid()
        {
            Assert.That(GlsPushSettings().IsValidAuthorizationHeader(BasicHeader(GlsPushUser, GlsPushPassword)), Is.True);
        }

        [Test]
        public void GLSPushSettings_SchemeIsCaseInsensitive()
        {
            var header = "basic " + BasicHeader(GlsPushUser, GlsPushPassword).Substring("Basic ".Length);

            Assert.That(GlsPushSettings().IsValidAuthorizationHeader(header), Is.True);
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("Bearer token")]
        [TestCase("Basic !!!not-base64!!!")]
        public void GLSPushSettings_WithMissingOrMalformedHeader_IsInvalid(string? header)
        {
            Assert.That(GlsPushSettings().IsValidAuthorizationHeader(header), Is.False);
        }

        [Test]
        public void GLSPushSettings_WithWrongPassword_IsInvalid()
        {
            Assert.That(GlsPushSettings().IsValidAuthorizationHeader(BasicHeader(GlsPushUser, "wrong")), Is.False);
        }

        [Test]
        public void GLSPushSettings_WithoutConfiguredCredentials_FailsClosed()
        {
            // Empty credentials must never match an empty "Basic :" header.
            Assert.That(GlsPushSettings(username: "", password: "").IsValidAuthorizationHeader(BasicHeader("", "")), Is.False);
        }

        #endregion GLS push authorization

        #region DPD key/value mapping

        [Test]
        public void DPDNotification_FromKeyValues_MapsAllQueryKeys()
        {
            var values = new Dictionary<string, string?>
            {
                ["pushid"] = "push-1",
                ["ref"] = "reference",
                ["pnr"] = "01905123456789",
                ["depot"] = "0191",
                ["status"] = "delivery_customer",
                ["statusdate"] = "21102026143000",
                ["weight"] = "1.5",
                ["receiver"] = "Homer",
                ["pod"] = "pod-link",
                ["services"] = "service",
                ["scaninfo"] = "scan"
            };

            var notification = DPDParcelStatusChangeNotification.FromKeyValues(values);

            Assert.Multiple(() =>
            {
                Assert.That(notification.PushId, Is.EqualTo("push-1"));
                Assert.That(notification.Reference, Is.EqualTo("reference"));
                Assert.That(notification.ParcelNumber, Is.EqualTo("01905123456789"));
                Assert.That(notification.Depot, Is.EqualTo("0191"));
                Assert.That(notification.Status, Is.EqualTo("delivery_customer"));
                Assert.That(notification.StatusDate, Is.EqualTo(new DateTime(2026, 10, 21, 14, 30, 0)));
                Assert.That(notification.Weight, Is.EqualTo("1.5"));
                Assert.That(notification.Receiver, Is.EqualTo("Homer"));
                Assert.That(notification.ProofOfDelivery, Is.EqualTo("pod-link"));
                Assert.That(notification.Services, Is.EqualTo("service"));
                Assert.That(notification.ScanInfo, Is.EqualTo("scan"));
            });
        }

        [Test]
        public void DPDNotification_FromKeyValues_IsCaseInsensitiveAndLeavesMissingKeysNull()
        {
            var notification = DPDParcelStatusChangeNotification.FromKeyValues(new Dictionary<string, string?> { ["PushID"] = "push-1" });

            Assert.Multiple(() =>
            {
                Assert.That(notification.PushId, Is.EqualTo("push-1"));
                Assert.That(notification.ParcelNumber, Is.Null);
                Assert.That(notification.Status, Is.Null);
                Assert.That(notification.StatusDate, Is.Null);
            });
        }

        #endregion DPD key/value mapping
    }

    /// <summary>
    /// The caller forwards the request it received from the provider; the controller reads everything from <c>Request</c>.
    /// This fills the request of the test controller the same way and processes it: a dictionary becomes the query string (DPD),
    /// anything else the JSON body (text as it is, JSON tokens and objects serialized).
    /// </summary>
    internal static class PushRequestExtensions
    {
        public static Task<IActionResult> ProcessPushNotification(this PushNotificationController controller, ShippingProviderType type, object payload, CancellationToken ct)
        {
            var request = controller.ControllerContext.HttpContext.Request;

            if (payload is IDictionary<string, string?> query)
            {
                request.Method = "GET";
                request.QueryString = QueryString.Create(query);
            }
            else
            {
                var text = payload switch
                {
                    string json => json,
                    Newtonsoft.Json.Linq.JToken token => token.ToString(Newtonsoft.Json.Formatting.None),
                    _ => Newtonsoft.Json.JsonConvert.SerializeObject(payload)
                };

                request.Method = "POST";
                request.ContentType = "application/json";
                request.Body = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text));
            }

            return controller.ProcessPushNotification(type, ct);
        }
    }
}
