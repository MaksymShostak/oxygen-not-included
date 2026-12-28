using MaksymShostak.OniModPipeline.RetailPlayer;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

/// <summary>Synthetic Windows x64 WTSINFOEXW responses. No interactive session is required.</summary>
public sealed class WorkshopDesktopTests
{
    // Deliberately nonzero alignment padding and a session ID wider than one byte.
    private static byte[] ActiveUnlocked() =>
    [
        1, 0, 0, 0, 0xAA, 0xBB, 0xCC, 0xDD,
        2, 1, 0, 0, // Session 258
        0, 0, 0, 0, // WTSActive
        1, 0, 0, 0  // WTS_SESSIONSTATE_UNLOCK
    ];

    [Test]
    [Arguments(4, 0)] // Disconnected and locked
    [Arguments(4, 1)] // Disconnected even if reported unlocked
    [Arguments(1, 1)] // Connected but inactive
    [Arguments(0, 0)] // Active but locked
    [Arguments(0, -1)] // Unknown lock state
    [Arguments(0, 2)] // Unexpected lock state
    [Arguments(99, 1)] // Unknown connection state
    public async Task RequiresBothActiveAndUnlocked(int state, int flags)
    {
        var response = new byte[232];
        ActiveUnlocked().CopyTo(response, 0);
        WorkshopDesktop.RequireVisibleSession(258, response);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(response.AsSpan(12), state);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(response.AsSpan(16), flags);
        await Assert.That(() => WorkshopDesktop.RequireVisibleSession(258, response)).Throws<InvalidDataException>();
    }

    [Test]
    public async Task RefusesAnotherSessionOrAnInvalidIdentity()
    {
        var response = ActiveUnlocked();
        WorkshopDesktop.RequireVisibleSession(258, response);
        await Assert.That(() => WorkshopDesktop.RequireVisibleSession(2, response)).Throws<InvalidDataException>();
        Array.Clear(response, 8, 4);
        await Assert.That(() => WorkshopDesktop.RequireVisibleSession(0, response)).Throws<InvalidDataException>();
        Array.Fill(response, byte.MaxValue, 8, 4);
        await Assert.That(() => WorkshopDesktop.RequireVisibleSession(-1, response)).Throws<InvalidDataException>();
    }

    [Test]
    public async Task RefusesIncompleteOrUnsupportedSessionRecords()
    {
        var response = ActiveUnlocked();
        WorkshopDesktop.RequireVisibleSession(258, response);
        await Assert.That(() => WorkshopDesktop.RequireVisibleSession(258, Array.Empty<byte>())).Throws<InvalidDataException>();
        await Assert.That(() => WorkshopDesktop.RequireVisibleSession(258, response[..19])).Throws<InvalidDataException>();
        response[0] = 2;
        await Assert.That(() => WorkshopDesktop.RequireVisibleSession(258, response)).Throws<InvalidDataException>();
    }
}
