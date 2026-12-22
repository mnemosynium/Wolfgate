#nullable enable
using System.Numerics;
using System.Threading.Tasks;
using Content.Server.DeviceLinking.Systems;
using Content.Shared.Explosion.Components;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._WG.Wolfmed;

/// <summary>A linked signaller only sets off a bomb collar from within the signaller's own range.</summary>
[TestFixture]
[TestOf(typeof(DeviceLinkSystem))]
public sealed class WolfmedBombCollarRangeTest : WolfmedGameTest
{
    private const string Collar = "ClothingNeckBombCollar";
    private const string WirelessCollar = "WGTestWirelessBombCollar";
    private const string Basic = "RemoteSignaller";
    private const string Advanced = "RemoteSignallerAdvanced";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: ClothingNeckBombCollar
  id: WGTestWirelessBombCollar
  components:
  - type: DeviceNetwork
    deviceNetId: Wireless
    receiveFrequencyId: BasicDevice
  - type: WirelessNetworkConnection
    range: 200
";

    [TestCase(Collar, Basic, 50f, true)]
    [TestCase(Collar, Basic, 200f, false)]
    [TestCase(Collar, Advanced, 500f, true)]
    [TestCase(Collar, Advanced, 5000f, false)]
    [TestCase(WirelessCollar, Basic, 50f, true)]
    [TestCase(WirelessCollar, Basic, 200f, false)]
    [TestCase(WirelessCollar, Advanced, 500f, true)]
    [TestCase(WirelessCollar, Advanced, 5000f, false)]
    public async Task SignalRespectsRangeTest(string collar, string signaller, float distance, bool shouldStart)
    {
        Assert.That(await SignalStartsTimer(collar, signaller, distance, otherMap: false), Is.EqualTo(shouldStart),
            $"{signaller} pressed {distance} m from {collar}: wrong timer state.");
    }

    [TestCase(Collar)]
    [TestCase(WirelessCollar)]
    public async Task SignalDoesNotCrossMapsTest(string collar)
    {
        Assert.That(await SignalStartsTimer(collar, Basic, 0f, otherMap: true), Is.False,
            $"{collar} was set off from another map.");
    }

    /// <summary>Links the pair side by side, moves the signaller away, presses it and reports whether the timer started.</summary>
    private async Task<bool> SignalStartsTimer(string collarId, string signallerId, float distance, bool otherMap)
    {
        var server = Pair.Server;
        await server.WaitIdleAsync();
        var entities = server.ResolveDependency<IEntityManager>();
        var links = entities.System<DeviceLinkSystem>();
        var transforms = entities.System<SharedTransformSystem>();
        var map = await CreateTestMap();
        EntityUid collar = default;
        EntityUid signaller = default;
        EntityUid? secondMap = null;

        await server.WaitAssertion(() =>
        {
            collar = entities.SpawnAttachedTo(collarId, map.GridCoords);
            signaller = entities.SpawnAttachedTo(signallerId, map.GridCoords);
            links.SaveLinks(null, signaller, collar, [("Pressed", "Timer")]);
            Assert.That(links.GetLinks(signaller, collar), Is.Not.Empty,
                "the signaller did not link to the collar.");

            var destination = transforms.GetMapCoordinates(collar).Offset(new Vector2(distance, 0f));
            if (otherMap)
            {
                secondMap = entities.System<SharedMapSystem>().CreateMap(out var mapId);
                destination = new MapCoordinates(destination.Position, mapId);
            }

            transforms.SetMapCoordinates(signaller, destination);
        });

        await Pair.RunTicksSync(5);

        await server.WaitAssertion(() =>
        {
            var from = transforms.GetMapCoordinates(signaller);
            var to = transforms.GetMapCoordinates(collar);
            Assert.That(from.MapId != to.MapId, Is.EqualTo(otherMap));
            Assert.That((from.Position - to.Position).Length(), Is.EqualTo(distance).Within(1f));
            Assert.That(entities.HasComponent<ActiveTimerTriggerComponent>(collar), Is.False, "the timer ran before the press.");
            links.InvokePort(signaller, "Pressed");
        });

        await Pair.RunTicksSync(5);

        var started = false;
        await server.WaitPost(() =>
        {
            started = entities.HasComponent<ActiveTimerTriggerComponent>(collar);
            entities.DeleteEntity(collar);
            entities.DeleteEntity(signaller);
            if (secondMap != null)
                entities.DeleteEntity(secondMap.Value);
        });
        return started;
    }
}
