# Campaign transfers

After a change-area message, the gateway normally waits for the leave
acknowledgement. The existing two-second fallback also applies when the
client goes quiet. A change emitted by a frame or by an input handler
arms the same deadline before wire translation. It cancels the outstanding
read only. The old connection stays writable for the destination message.
Server shutdown takes precedence and the save queue still drains before
the transfer request.

If Auth rejects the request after any existing portal fallback, the gateway
closes through its usual save and leave path. Recovery requires reconnecting.
A failed destination write releases an unclaimed assignment. A new connection
that already consumed the arrival owns its destination.

On arrival, consider walkable markers near the return gate. When that gate
has no usable landing, try another gate to the same area before using the
original fallback. Existing area-specific recovery and map overrides remain
in effect.

CampaignSeed also handles four repeatable terrain failures when the
configured campaign seed is 2. G4_2_2, G4_3_2 and G4_12 use seed 1.
G6_6_2 uses seed 3, as it already did for configured seed 1. The instance
directory selects these values before it issues the ticket. Raw generation
on seed 2 can still fail. A fallback selects a known layout and leaves
other seeds and direct generator calls intact.

With local data, run Campaign_seed_two_uses_a_walkable_layout_instead_of_town_rescue
to check the actual area hashes, terrain, spawn and Act 4 return gates.
The Nexus uses scripted travel. Audit_later_areas_and_rescue_destinations
reports raw and effective results separately.

Run the focused checks from the repository root.

    dotnet test tests/GameServer.Gateway.Tests -c Release --filter FullyQualifiedName~Poe2TransferTests

These checks use a local loopback stream, simulated control responses and
synthetic gates. The repeated crossing check consumes 32 consecutive arrival
tickets. Client loading screens and generated campaign connectivity require
independent checks.
