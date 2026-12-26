// -----------------------------------------------------------------------------
// <copyright file="ODataQueryOptionsDocumentFilter.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// </copyright>
//------------------------------------------------------------------------------

using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Swashbuckle.AspNetCore.Community.OData.OpenApi
{
    /// <summary>
    /// Adds OData query options ($filter, $select, $expand, $orderby, $top, $skip, $count, $search, $format)
    /// to GET operations for collection-style OData paths.
    /// </summary>
    /// <remarks>
    /// Initializes a new instance of the <see cref="ODataQueryOptionsDocumentFilter"/> class.
    /// </remarks>
    /// <param name="settings">The settings for OData query options.</param>
    public class ODataQueryOptionsDocumentFilter(ODataQueryOptionsSettings? settings = null) : IDocumentFilter
    {
        private readonly ODataQueryOptionsSettings settingsValue = settings ?? new ODataQueryOptionsSettings();

        /// <inheritdoc/>
        public void Apply(OpenApiDocument swaggerDoc, DocumentFilterContext context)
        {
            _ = context;
            ODataQueryOptionsApplier.Apply(swaggerDoc, this.settingsValue, model: null);
        }
    }

    /// <summary>
    /// Settings for OData query options documentation.
    /// </summary>
    public class ODataQueryOptionsSettings
    {
        /// <summary>
        /// Gets or sets a value indicating whether to enable the $filter parameter. Default: true.
        /// </summary>
        public bool EnableFilter { get; set; } = true;

        /// <summary>
        /// Gets or sets a value indicating whether to enable the $select parameter. Default: true.
        /// </summary>
        public bool EnableSelect { get; set; } = true;

        /// <summary>
        /// Gets or sets a value indicating whether to enable the $expand parameter. Default: true.
        /// </summary>
        public bool EnableExpand { get; set; } = true;

        /// <summary>
        /// Gets or sets a value indicating whether to enable the $orderby parameter. Default: true.
        /// </summary>
        public bool EnableOrderBy { get; set; } = true;

        /// <summary>
        /// Gets or sets a value indicating whether to enable the $top parameter. Default: true.
        /// </summary>
        public bool EnableTop { get; set; } = true;

        /// <summary>
        /// Gets or sets the maximum value for $top. Default: 100.
        /// </summary>
        public int MaxTop { get; set; } = 100;

        /// <summary>
        /// Gets or sets the default value for $top. Default: 50.
        /// </summary>
        public int DefaultTop { get; set; } = 50;

        /// <summary>
        /// Gets or sets a value indicating whether to enable the $skip parameter. Default: true.
        /// </summary>
        public bool EnableSkip { get; set; } = true;

        /// <summary>
        /// Gets or sets a value indicating whether to enable the $count parameter. Default: true.
        /// </summary>
        public bool EnableCount { get; set; } = true;

        /// <summary>
        /// Gets or sets a value indicating whether to enable the $search parameter. Default: false.
        /// </summary>
        public bool EnableSearch { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether to enable the $format parameter. Default: true.
        /// </summary>
        public bool EnableFormat { get; set; } = true;

        /// <summary>
        /// Gets or sets a value indicating whether to add pagination response annotations. Default: true.
        /// </summary>
        public bool EnablePagination { get; set; } = true;

        /// <summary>
        /// Gets or sets a value indicating whether to derive entity-specific example hints in parameter descriptions
        /// from the EDM model when explicit examples are not configured. Default: true.
        /// </summary>
        public bool DeriveExamplesFromEdm { get; set; } = true;

        /// <summary>
        /// Gets or sets an optional explicit example filter expression for documentation. Default: null.
        /// </summary>
        public string? FilterExample { get; set; }

        /// <summary>
        /// Gets or sets an optional explicit example select expression for documentation. Default: null.
        /// </summary>
        public string? SelectExample { get; set; }

        /// <summary>
        /// Gets or sets an optional explicit example expand expression for documentation. Default: null.
        /// </summary>
        public string? ExpandExample { get; set; }

        /// <summary>
        /// Gets or sets an optional explicit example orderby expression for documentation. Default: null.
        /// </summary>
        public string? OrderByExample { get; set; }

        internal ODataQueryOptionsSettings Clone() => new()
        {
            EnableFilter = this.EnableFilter,
            EnableSelect = this.EnableSelect,
            EnableExpand = this.EnableExpand,
            EnableOrderBy = this.EnableOrderBy,
            EnableTop = this.EnableTop,
            MaxTop = this.MaxTop,
            DefaultTop = this.DefaultTop,
            EnableSkip = this.EnableSkip,
            EnableCount = this.EnableCount,
            EnableSearch = this.EnableSearch,
            EnableFormat = this.EnableFormat,
            EnablePagination = this.EnablePagination,
            DeriveExamplesFromEdm = this.DeriveExamplesFromEdm,
            FilterExample = this.FilterExample,
            SelectExample = this.SelectExample,
            ExpandExample = this.ExpandExample,
            OrderByExample = this.OrderByExample
        };
    }
}
