# Vantage API

Set `Authentication__Authority` to the HTTPS authority for your identity provider and `Authentication__Audience` to the audience your provider issues for this API. Run `dotnet run --project VantageApi` from the repository root.

Send an access token as `Authorization: Bearer <token>` and POST `{ "query": "{ status }" }` as `application/json` to `/graphql`. An authenticated request returns `{"data":{"status":"ok"}}`.

WebSocket clients use the `graphql-transport-ws` subprotocol on `/graphql`. Send `{"type":"connection_init","payload":{"Authorization":"Bearer <token>"}}` and wait for `connection_ack` before starting a GraphQL operation.

Use `subscription { loadUpdates(homeId: "<home ID>") { homeId loadId level controllerAvailable resubscribeRequired } }` for current levels and live updates to the home's configured loads. The operation sends a `controllerAvailable: false` event with no load ID or level when the controller goes offline. It retries while the operation is active and sends fresh levels after reconnecting. Complete the operation when leaving the home. If delivery falls behind, the final event has `resubscribeRequired: true` and the operation completes. A new subscription refreshes the display with current levels.

## Registering homes

Each home belongs to the subject (`sub` claim) of the access token used to create it. Configure which controller networks a subject can register. An exact address can be assigned with an IPv4 `/32` or IPv6 `/128`. For example, in `appsettings.json`:

```json
{
  "Homes": {
    "FilePath": "/var/lib/vantage-api/homes.json",
    "ControllerNetworks": [
      { "Subject": "alice", "Cidr": "192.168.42.0/24" },
      { "Subject": "bob", "Cidr": "fd00:1234::24/128" }
    ]
  }
}
```

Use private IPv4, shared-address VPN IPv4, or IPv6 unique local ranges. Choose CIDRs that match the controller networks assigned to each subject. A registration requires a literal unicast address in one of that subject's configured ranges. Without a configured range, that subject cannot register controllers.

The registry defaults to `artifacts/homes.json` under the host content root. Set `Homes__FilePath` to a file on persistent storage for deployment. Use one application process per registry file. The application stores owner subjects, private IP addresses, and load IDs in the file. Keep access to its directory limited to the application and its administrators.

Add a home with the `addHome` mutation and list your homes with the `homes` query. Registering and listing are configuration operations with no controller connection.

```graphql
mutation {
  addHome(label: "Main home", controllerAddress: "192.168.42.15", loadIds: [42, 43]) {
    id
    label
  }
}
```

```graphql
query {
  homes {
    id
    label
    controllerAddress
    loadIds
  }
}
```

Read a configured load's current level from its controller with the `load` query. The `level` value is a percentage.

```graphql
query ReadLoad($homeId: ID!, $loadId: ID!) {
  load(homeId: $homeId, loadId: $loadId) {
    id
    level
  }
}
```

Use `setLoadLevel` with a percentage from 0 to 100. Omit `rampSeconds` for an immediate change. A `sent` acknowledgment means the controller command was written. Use the `load` query to read back the actual level.

```graphql
mutation DimLoad($homeId: ID!, $loadId: ID!) {
  setLoadLevel(homeId: $homeId, loadId: $loadId, level: 65, rampSeconds: 1.5) {
    sent
  }
}
```

Remove a home you own with `removeHome`. It ends that home's active subscriptions, waits for work already using its controller session, and returns the deleted ID. Other homes can continue to use the same controller. A missing ID and a home belonging to another subject both return `HOME_NOT_FOUND`.

```graphql
mutation RemoveHome($homeId: ID!) {
  removeHome(homeId: $homeId) {
    id
  }
}
```
