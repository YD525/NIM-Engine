using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NIMEngine.Language;
using NIMEngine.Unit;

namespace NIMEngine.Translate
{
    /// <summary>
    /// Translates domain requests independently from scheduling and persistence policy.
    /// </summary>
    public interface ITranslationProvider
    {
        /// <summary>
        /// Translates one request and distinguishes cancellation through <see cref="OperationCanceledException"/>.
        /// </summary>
        /// <param name="request">The provider-neutral translation request.</param>
        /// <param name="cancellationToken">The token that cancels provider work.</param>
        /// <returns>A task containing the translated units.</returns>
        Task<UnitGroup> TranslateAsync(TranslationRequest request, CancellationToken cancellationToken);
    }

    /// <summary>
    /// Persists and retrieves translated domain results without exposing a storage implementation.
    /// </summary>
    public interface ITranslationStore
    {
        /// <summary>
        /// Attempts to retrieve a previously stored translation.
        /// </summary>
        /// <param name="request">The request used as the storage key.</param>
        /// <param name="result">Receives the stored result when available.</param>
        /// <returns><c>true</c> when a result was found; otherwise, <c>false</c>.</returns>
        bool TryGet(TranslationRequest request, out UnitGroup result);

        /// <summary>
        /// Stores a completed translation.
        /// </summary>
        /// <param name="request">The request used as the storage key.</param>
        /// <param name="result">The translated units to persist.</param>
        void Store(TranslationRequest request, UnitGroup result);
    }

    /// <summary>
    /// Applies execution and cancellation policy to translation requests.
    /// </summary>
    public interface ITranslationScheduler
    {
        /// <summary>
        /// Executes requests using the supplied provider and store.
        /// </summary>
        /// <param name="requests">The requests to execute in their required result order.</param>
        /// <param name="provider">The provider that performs missing translations.</param>
        /// <param name="store">The store used for cache lookup and persistence.</param>
        /// <param name="cancellationToken">The token that cancels scheduled work.</param>
        /// <returns>A task containing results in request order.</returns>
        Task<IReadOnlyList<UnitGroup>> ExecuteAsync(
            IReadOnlyList<TranslationRequest> requests,
            ITranslationProvider provider,
            ITranslationStore store,
            CancellationToken cancellationToken);
    }
}
