using System.Buffers.Binary;

namespace NanoVideo.Media.Tests;

public sealed class MidiSourceTests
{
    [Fact]
    public void MapsOverlappingNotesAcrossTempoChangesAndTrackOffsets()
    {
        var midi = MidiSource.Parse(Score(), 0.25);
        Assert.Equal(6.5, midi.DurationSeconds.TotalSeconds);
        Assert.Equal("Piano", midi.Tracks[1].Name);
        Assert.Equal([120d, 60d], midi.Tempos.Select(change => change.Bpm));
        Assert.Equal(0.75, midi.Tempos[1].Time.TotalSeconds);
        Assert.Equal(new MidiMarker(1.75, "A", 0), Assert.Single(midi.Markers));
        var sustained = Assert.Single(midi.Query(2, 3, 1));
        Assert.Equal(0.25, sustained.Start.TotalSeconds);
        Assert.Equal(4.75, sustained.End.TotalSeconds);
        Assert.Equal(1, sustained.Velocity);
        Assert.Equal(60, sustained.Pitch);
        Assert.Equal(2, midi.Query(0.75, 1.75).Count);
        Assert.Empty(midi.Query(4.75, 5));
        Assert.Empty(midi.Query(0, 0.25));
        Assert.Empty(midi.Query(0.5, 1, 0));
        var early = MidiSource.Parse(Score(), -1);
        Assert.Equal(-1, early.Notes[0].Start);
        Assert.Equal(2, early.Query(0, 0.01).Count);
    }

    [Fact]
    public void ComputesBarBoundariesAndDenominatorBeatsAfterMeterChange()
    {
        var midi = MidiSource.Parse(Score(), 0.25);
        Assert.Equal([0.25, 3.75, 5.25], midi.Bars.Select(bar => bar.Time));
        Assert.Equal(0, midi.PositionAt(0).Bar);
        Assert.Equal(new MidiPosition(1, 2, 60, 4, 4), midi.PositionAt(0.75));
        Assert.Equal(new MidiPosition(2, 1, 60, 3, 8), midi.PositionAt(3.75));
        Assert.Equal(new MidiPosition(2, 2, 60, 3, 8), midi.PositionAt(4.25));
        Assert.Equal(new MidiPosition(3, 1, 60, 3, 8), midi.PositionAt(5.25));
    }

    [Fact]
    public void DistinguishesChannelsAndHandlesRepeatedPitchAndRunningStatus()
    {
        var data = FileData(
        [
            0, 0x90, 60, 123, 0, 60, 89, 0, 0x91, 60, 64,
            0x83, 0x60, 0x80, 60, 0, 0x83, 0x60, 0x81, 60, 0,
            0x83, 0x60, 0xff, 0x2f, 0
        ]);
        var midi = MidiSource.Parse(data);
        Assert.Equal(0.5, Assert.Single(midi.Notes, note => note.Velocity == 123f / 127).End.TotalSeconds);
        Assert.Equal(1, Assert.Single(midi.Notes, note => note.Velocity == 64f / 127).End);
        Assert.Equal(1.5, Assert.Single(midi.Notes, note => note.Velocity == 89f / 127).End.TotalSeconds);
    }

    [Fact]
    public void RejectsMalformedChunksAndUnsupportedTiming()
    {
        var file = Score();
        Assert.Throws<InvalidDataException>(() => MidiSource.Parse(file[..^1]));
        Assert.Throws<InvalidDataException>(() => MidiSource.Parse(FileData([0, 0x40, 0x42])));
        Assert.Throws<InvalidDataException>(() => MidiSource.Parse(FileData([0, 0xff, 0x51, 3, 0, 0, 0])));
        file[12] = 0xe7;
        Assert.Throws<NotSupportedException>(() => MidiSource.Parse(file));
    }

    private static byte[] Score() => FileData(
    [
        0, 0xff, 0x58, 4, 4, 2, 24, 8,
        0x83, 0x60, 0xff, 0x51, 3, 0x0f, 0x42, 0x40,
        0x83, 0x60, 0xff, 6, 1, 65,
        0x87, 0x40, 0xff, 0x58, 4, 3, 3, 24, 8,
        0x8b, 0x20, 0xff, 0x2f, 0
    ],
    [
        0, 0xff, 3, 5, 80, 105, 97, 110, 111,
        0, 0x90, 60, 127, 0x83, 0x60, 64, 64,
        0x83, 0x60, 64, 0, 0x8b, 0x20, 0x80, 60, 0, 0, 0xff, 0x2f, 0
    ]);

    private static byte[] FileData(params byte[][] tracks)
    {
        using var file = new MemoryStream();
        file.Write("MThd"u8);
        file.Write([0, 0, 0, 6, 0, (byte)(tracks.Length - 1), 0, (byte)tracks.Length, 1, 0xe0]);
        Span<byte> size = stackalloc byte[4];
        foreach (var track in tracks)
        {
            file.Write("MTrk"u8);
            BinaryPrimitives.WriteInt32BigEndian(size, track.Length);
            file.Write(size);
            file.Write(track);
        }
        return file.ToArray();
    }
}
