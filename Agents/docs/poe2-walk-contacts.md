# Walking through irregular server ticks

A held direction advances in spatial steps of up to a quarter of a cell.
A tick that ends partway through a step only moves the requested distance.
The next tick checks the rest against the current terrain before using it.
This keeps the same wall slide across frame boundaries and lets a door close.
At a solid wall the walk can still cover the distance to the near edge.
Changing direction or relocating the player invalidates the pending step.
Repeated input with the same heading preserves it.

A point move has a finite distance budget. A slide can spend this budget
one cell short of a waypoint. Only a walkable adjacent goal can receive
a final leg. The same corner checks apply and the leg consumes movement
time and distance. A position correction recomputes the route to the
original goal. Stopping or placing the walker cancels the click.

Run the following from the repository root.

    dotnet test tests/GameServer.Core.Tests -c Release --filter FullyQualifiedName~DirectionWalk

DirectionWalkContactTests covers unequal sampling, changing input strength,
turns away from contact, position changes, opening and closing doors, exact
grid edges and short final legs. To compare a generated layout, replay each
route with identical input changes and vary only the intermediate sampling
times. Check final cells, intermediate occupancy and each reachable waypoint.
Client prediction, rendering time and latency require separate measurement.
