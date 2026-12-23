# Cloud relay

This service is only a relay. It does not store or access the user's Godot project files.

Required Railway variables:
- `RELAY_AGENT_TOKEN`: random secret, at least 32 characters, shared only with the paired Windows companion.
- `RELAY_CLIENT_TOKEN`: separate random secret, at least 32 characters, used by authorized remote clients.

The Windows companion must open an outbound TLS WebSocket to `/agent` with `Authorization: Bearer <RELAY_AGENT_TOKEN>`. Authorized clients may POST JSON to `/api/command` with `Authorization: Bearer <RELAY_CLIENT_TOKEN>`. Only the narrow file-list/read/write and Godot-validation command set is accepted.

The companion-side WebSocket worker and end-to-end pairing flow are not yet implemented. Do not treat this service as a finished remote-control product until those pieces and security tests are complete.
