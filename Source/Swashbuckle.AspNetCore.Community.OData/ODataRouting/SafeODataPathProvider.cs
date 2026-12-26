// -----------------------------------------------------------------------------
// <copyright file="SafeODataPathProvider.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.OData.Edm;
using Microsoft.OpenApi.OData;
using Microsoft.OpenApi.OData.Edm;

namespace Swashbuckle.AspNetCore.Community.OData.ODataRouting
{
    /// <summary>
    /// Wraps an <see cref="IODataPathProvider"/> and filters out media-entity path shapes
    /// that trigger <see cref="ArgumentNullException"/> in Microsoft.OpenApi.OData 3.2.1.
    /// </summary>
    internal sealed class SafeODataPathProvider(IODataPathProvider? innerProvider = null) : IODataPathProvider
    {
        private readonly IODataPathProvider inner = innerProvider ?? new ODataPathProvider();

        /// <inheritdoc/>
        public bool CanFilter(IEdmElement element) => this.inner.CanFilter(element);

        /// <inheritdoc/>
        public IEnumerable<ODataPath> GetPaths(IEdmModel model, OpenApiConvertSettings settings) =>
            this.inner.GetPaths(model, settings).Where(IsSafePath);

        /// <summary>
        /// Wraps <paramref name="provider"/> unless it is already a <see cref="SafeODataPathProvider"/>.
        /// </summary>
        internal static IODataPathProvider Wrap(IODataPathProvider? provider) =>
            provider is SafeODataPathProvider safe ? safe : new SafeODataPathProvider(provider);

        /// <summary>
        /// Returns <c>false</c> for media-entity path shapes where Microsoft.OpenApi.OData 3.2.1's
        /// MediaEntityGetOperationHandler passes a null vocabulary target to GetDescriptionAnnotation.
        /// </summary>
        internal static bool IsSafePath(ODataPath path)
        {
            if (path.Kind != ODataPathKind.MediaEntity)
            {
                return true;
            }

            if (path.Count < 2)
            {
                return false;
            }

            var penultimate = path.Segments[path.Count - 2];

            return path.LastSegment switch
            {
                ODataStreamContentSegment => IsSafeStreamContentPredecessor(path, penultimate),
                ODataStreamPropertySegment => penultimate is ODataKeySegment or ODataNavigationPropertySegment or ODataNavigationSourceSegment,
                _ => false
            };
        }

        private static bool IsSafeStreamContentPredecessor(ODataPath path, ODataSegment penultimate)
        {
            if (penultimate is ODataKeySegment keySegment)
            {
                if (keySegment.EntityType.Key().Count() != 1)
                {
                    return false;
                }

                // When keyed through a navigation property, upstream expects the nav property to be declared on the preceding entity type.
                if (path.Count >= 4 && path.Segments[path.Count - 3] is ODataNavigationPropertySegment parentNav)
                {
                    return ReferenceEquals(parentNav.NavigationProperty.DeclaringType, path.Segments[path.Count - 4].EntityType);
                }

                return true;
            }

            if (penultimate is ODataNavigationPropertySegment navSegment)
            {
                return path.Count >= 3
                    && ReferenceEquals(navSegment.NavigationProperty.DeclaringType, path.Segments[path.Count - 3].EntityType);
            }

            return false;
        }
    }
}
