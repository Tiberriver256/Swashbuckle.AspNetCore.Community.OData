# Validation harness checklist

Manual checklist for verifying Swagger UI rendering and live execution against `Examples/ValidationHarness`.

## Run the app

```bash
dotnet run --project Examples/ValidationHarness/ValidationHarness.csproj
```

Open the Swagger URL printed at startup (default: `http://localhost:5000/swagger`).

## Checks

### 1. Swagger UI documents

- [ ] Swagger UI opens with zero console or schema errors.
- [ ] Three definitions appear in the top-right selector:
  - `OData API v1 (Default Route)`
  - `OData API v2 (Advanced)`
  - `Standard REST API`

### 2. OData query options and "Try it out"

Open `OData API v1`, expand `Products`, then open `GET /Products`.

- [ ] `$filter`, `$select`, `$expand`, `$orderby`, `$top`, `$skip`, `$count`, `$search`, and `$format` appear as optional query parameters.
- [ ] `$filter`, `$select`, `$expand`, and `$orderby` show EDM-derived examples using `Product` properties (`Price`, `Name`, `Category`, `Supplier`), not placeholder fields.
- [ ] `$top` has `integer` type, minimum `1`, and maximum `100` (from `[EnableQuery]` and global settings).
- [ ] Optional query parameters (`$top`, `$count`, `$format`) have no pre-filled `default` value.
- [ ] Clicking **Try it out** then **Execute** with no edits sends `GET /odata/Products` and returns HTTP `200`.

### 3. Per-endpoint `[EnableQuery]` filtering

- [ ] Endpoints with restricted `[EnableQuery]` settings show only their allowed query options.
- [ ] Single-entity (`GET /Products({key})`), singleton (`GET /PrimarySupplier`), and raw-value (`GET /Categories({key})/Name/$value`) endpoints do not show collection query parameters (`$filter`, `$orderby`, `$top`, `$skip`, `$count`).

### 4. Controller metadata bridge

- [ ] Operations with XML doc comments show `<summary>` and `<remarks>` in Swagger UI.
- [ ] Operations marked with `[Authorize]` show a lock icon when a security scheme is configured.
- [ ] Operations marked with `[Obsolete]` appear struck through as deprecated.

### 5. CRUD operations and HTTP methods

Under `Products`:

- [ ] `GET /Products` (list)
- [ ] `POST /Products` (create with request body schema)
- [ ] `GET /Products({key})` (single entity)
- [ ] `PUT /Products({key})` (full update)
- [ ] `PATCH /Products({key})` (partial update)
- [ ] `DELETE /Products({key})` (delete)

### 6. Method overloads and property paths

Under `Categories`:

- [ ] `GET /Categories`
- [ ] `GET /Categories({key})`
- [ ] `GET /Categories({key})/Products`
- [ ] `GET /Categories({key})/Name`
- [ ] `GET /Categories({key})/Name/$value`

### 7. Functions, actions, singletons, complex types, and `$ref`

- [ ] `GET /Products/GetByPriceRange(minPrice={minPrice},maxPrice={maxPrice})` lists `minPrice` and `maxPrice` parameters.
- [ ] `POST /Products({key})/Rate` lists `rating` and `comment` parameters.
- [ ] `GET /PrimarySupplier` appears under `Suppliers`.
- [ ] `GET /Suppliers({key})/Address` documents the `Address` complex type.
- [ ] `GET`, `PUT`, and `DELETE` paths for `/Products({key})/Category/$ref` appear.

### 8. Multiple API versions

- [ ] `v1` (`odata` prefix) lists `Products`, `Categories`, `Suppliers`, and `PrimarySupplier`.
- [ ] `v2` (`v2` prefix) lists `Products`, `Categories`, `Customers`, `CanPurchase`, and `GetPremium`.
- [ ] `Standard REST API` (`non-odata`) lists non-OData controller endpoints.

### 9. Raw OpenAPI JSON

Open `/swagger/v1/swagger.json` and check:

- [ ] Document parses as valid OpenAPI 3.x JSON.
- [ ] `info.title` is `"OData Validation API (v1)"`.
- [ ] `components.parameters` contains shared `$filter`, `$select`, `$orderby`, `$top`, `$skip`, `$count`, `$search`, and `$format` definitions (enabled via `UseComponentQueryParameters = true`).
- [ ] `components.schemas` contains `Product`, `Category`, `Supplier`, and `Address`.
- [ ] Live query requests return HTTP `200`:
  - `GET /odata/Products?$top=5`
  - `GET /odata/Products?$filter=Price gt 50`
  - `GET /odata/Products?$select=Id,Name,Price`
  - `GET /odata/Products?$expand=Category`
  - `GET /odata/Products(1)`
  - `GET /odata/Categories(1)/Name`
  - `GET /odata/PrimarySupplier`
