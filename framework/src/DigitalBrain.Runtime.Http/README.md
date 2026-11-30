# DigitalBrain.Runtime.Http

The HTTP edge seam for DigitalBrain modules on ASP.NET Core (09-03). It references the ASP.NET Core shared framework and
`DigitalBrain.Capabilities.Identity` only: no Orleans.

- `IModuleHttpSurface.Map(brainGroup)`: a module's routes. Register with `services.AddModuleHttpSurface<T>()`; the
  host maps every registered surface with one `endpoints.MapModuleHttpSurfaces()` call. Every route needs an
  authenticated caller (401 otherwise) unless it calls `.AllowAnonymous()` explicitly.
- `BrainRouteGroups.Brain(endpoints)`: `/brains/{brainId}` with the brain id check (400), the membership check
  (`BrainRouteGroups.Decide`: `IBrainAccess` when registered, otherwise fail-closed identity@1 `IIdentity.Membership`),
  optional on-first-access provisioning (`IBrainRouteInitializer`), and `GuestBrainDoor` metadata (add
  `BrainRouteGroups.GuestClosed.Instance` to close a group to guests). `BrainRouteGroups.MemberOf(http)` returns the
  checked member, and the endpoint runs under the caller with the standing that member proves (`BrainRouteGroups.Stood`). `BrainRouteGroups.Session(endpoints)` checks the brain id only.
- `ISessionIssuer`: `IssueAsync(HttpContext, SessionRequest)` and `EndAsync(HttpContext)` write and clear the session
  cookie for identity@1 `ISessions`. `SessionPrincipal.Create` builds the cookie principal: the `principal`,
  `account`, `brain` and `role` claims come from the member only, and a request naming one of them is rejected.
- `JournalTailEndpoints.Map(endpoints)`: `GET /brains/{brainId}/journal/tail?since=<seq>` behind the same membership
  check, a server-sent event stream of the brain journal for the debugger. Each `journaled-signal` event carries
  `{"signals":[{seq,publisher,alias,traceId,causationId,at}]}`: the signals `ISignalHistory.Watch` yields after `since`
  (exclusive, default 0), coalesced into batches at most 100 ms apart. `alias` is the signal's `[Signal]` alias (the
  journaled alias for a type that is not loaded); payloads are not sent, read them through the brain's history reads
  (`Read`/`ReadTrace`). `MapModuleHttpSurfaces()` maps it; the history comes from the `Func<BrainId, ISignalHistory>`
  the Orleans runtime registers with its brain storage (503 when none is registered).
- `WebhookGate.Admit` (`DigitalBrain.Runtime.Http.Webhooks`): the decision for one delivery to `POST /hooks/{connector}/{hook}`
  (`WebhookRoutes`), where the hook is an opaque random id per connection. A delivery is let in when the `WebhookScheme`'s
  signature header holds with the connection's own secret (`WebhookSignature`, hex HMAC-SHA256), or when
  `Authorization: Service <jwt>` is a service assertion from a trusted issuer for `webhooks.forward`, signed for the hook URL's
  origin (`WebhookRoutes.AudienceOf`), with the brain as subject and bound to `POST`, the path and query and the exact body.
  The caller dedupes by delivery id and by the returned assertion id. `IPublicIngress` is the public base URL hooks are
  registered under, and its change notification. `WebhookGoldenVectors` ship one signed delivery per scheme and one forwarded
  delivery for every implementation to prove itself against.

It replaces the os `IAuthorityHttpExtension` and `BrainRoutes` pair; the os keeps its own path until 09-06.
