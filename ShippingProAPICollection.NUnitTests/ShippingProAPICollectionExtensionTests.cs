using ShippingProAPICollection.Models;
using ShippingProAPICollection.Provider.DPD;
using ShippingProAPICollection.Provider.TRANSOFLEX;

namespace ShippingProAPICollection.NUnitTests
{
    [TestFixture]
    public class ShippingProAPICollectionExtensionTests
    {
        [Test]
        public void CreateService_WithoutDI_BuildsProvidersByContractID()
        {
            var settings = new ShippingProAPICollectionSettings(new ShippingProAPIShipFromAddress
            {
                Name = "Homer Simpson", Street = "Simpsonstreet 1", ContactName = "Maggie Simpson", CountryIsoA2Code = "DE",
                City = "Springfield", Email = "homer@duffbeer.de", PostCode = "73479", Phone = "123456789"
            });
            settings.AddSettings("DPD", new DPDSettings { ApiDomain = "ws-stage", APILanguage = "de_DE", DepotNumber = "0191", Username = "u", Password = "p" });
            settings.AddSettings("TOF", new TOFSettings { ApiDomain = "https://ichwillnurtesten.tof.de", Username = "u", Password = "p", CustomerNr = "1" });

            var service = settings.CreateService();

            Assert.That(service.providerServices.Keys, Is.EquivalentTo(new[] { "DPD", "TOF" }));
            Assert.That(service.providerServices["DPD"], Is.InstanceOf<DPDShipmentService>());
            Assert.That(service.providerServices["TOF"], Is.InstanceOf<TOFShipmentService>());
        }
    }
}
