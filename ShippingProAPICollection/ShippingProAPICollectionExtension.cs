using Microsoft.Extensions.Caching.Memory;

namespace ShippingProAPICollection
{
    /// <summary>
    /// For callers without dependency injection (e.g. an app using this project as a submodule): build the settings in code
    /// with the secrets of the caller, like the unit tests do, then call <see cref="CreateService"/>.
    /// </summary>
    public static class ShippingProAPICollectionExtension
    {
        // Shared by every service built here, so provider auth tokens stay cached between services (DI hosts use their own cache).
        private static readonly MemoryCache Cache = new MemoryCache(new MemoryCacheOptions());

        /// <summary>
        /// Builds the service from <paramref name="settings"/>. Keep the returned instance instead of building one per call.
        /// </summary>
        public static ShippingProAPICollectionService CreateService(this ShippingProAPICollectionSettings settings) =>
            new ShippingProAPICollectionService(Cache, settings);
    }
}
