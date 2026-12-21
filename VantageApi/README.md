# Vantage API

Set `Authentication__Authority` to the HTTPS authority for your identity provider and `Authentication__Audience` to the audience your provider issues for this API. Run `dotnet run --project VantageApi` from the repository root.

Send an access token as `Authorization: Bearer <token>` and POST `{ "query": "{ status }" }` as `application/json` to `/graphql`. An authenticated request returns `{"data":{"status":"ok"}}`.
