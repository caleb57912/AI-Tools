using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

// Audio and video. The sound and picture are copied as they are, and the tags around them are dropped or blanked.
class MediaFile : ScrubFile
{
    // ===================== VARIABLES =====================
    static readonly string[] VideoFolders = { "moov", "trak", "mdia", "minf", "stbl", "edts", "dinf", "mvex", "moof", "traf" };
    static readonly string[] VideoTags = { "udta", "meta", "uuid", "free", "skip", "XMP_", "ID32" };
    static readonly string[] VideoTopLevel = { "ftyp", "moov", "mdat", "wide", "moof", "mfra", "sidx", "styp", "pnot" };
    static readonly string[] VideoTracks = { "vide", "soun", "text", "sbtl", "subt", "clcp" };
    static readonly string[] TextTracks = { "text", "sbtl", "subt", "clcp" };

    // Text that looks like a position: two numbers with at least three decimals, close together. Read up to this many letters of each piece.
    const string LocationText = @"\d{1,3}\.\d{3,}\D{1,20}\d{1,3}\.\d{3,}";
    const int MostText = 1 << 20;

    // Real videos nest fewer than 10 folders
    const int DeepestFolder = 16;
    const int LargestNote = 1 << 20;

    // MP3 frames in a row that prove the sound changed format
    const int FramesToBelieve = 5;

    // Parts a player needs inside those folders. Anything else is blanked, such as the location some dashcams store.
    static readonly string[] VideoParts = { "mvhd", "iods", "mvex", "tkhd", "tref", "tapt", "load", "clip", "matt", "imap", "mdhd", "hdlr", "elng", "vmhd", "smhd", "nmhd", "sthd", "hmhd", "gmhd", "dref", "stsd", "stts", "ctts", "cslg", "stss", "stps", "stsc", "stsz", "stz2", "stco", "co64", "sdtp", "sbgp", "sgpd", "subs", "saiz", "saio", "stdp", "padb", "stsh", "elst", "mehd", "trex", "leva", "mfhd", "tfhd", "tfdt", "trun", "pssh", "senc", "ctab" };

    // A trim shorter than this is only the player lining up sound and picture
    const double ShortestTrim = 1;
    static readonly string[] WavParts = { "fmt ", "fact", "data" };
    // =====================================================

    enum Kind { Mp3, Wav, Flac, Mp4 }
    struct Piece { public long Start, Length; }
    struct Box { public string Name; public long Start, Body, End; }

    static readonly Encoding Latin = Encoding.GetEncoding(28591);
    Kind kind;
    bool inFragments;
    readonly string source;
    readonly long openedSize;
    readonly DateTime openedTime;
    // A change to make while copying: new bytes, or zeros when Data is empty
    struct Patch { public long Start, Length; public byte[] Data; }
    readonly List<Patch> patches = new List<Patch>();
    readonly List<Piece> keep = new List<Piece>();

    public static bool IsMedia(string start, string extension) =>
        start.StartsWith("ID3") || start.StartsWith("fLaC") || start.StartsWith("RIFF") && start.Substring(8, 4) == "WAVE" ||
        new[] { "ftyp", "moov", "mdat", "wide", "free" }.Contains(start.Substring(4, 4)) || extension == ".mp3" && start[0] == 0xFF && start[1] >= 0xE0;

    public MediaFile(string path, string start)
    {
        source = path;
        var details = new FileInfo(path);
        openedSize = details.Length;
        openedTime = details.LastWriteTimeUtc;
        kind = start.StartsWith("fLaC") ? Kind.Flac : start.StartsWith("RIFF") ? Kind.Wav : start.StartsWith("ID3") || start[0] == 0xFF ? Kind.Mp3 : Kind.Mp4;
        using (var file = File.OpenRead(path))
        {
            if (kind == Kind.Mp3) ReadMp3(file);
            else if (kind == Kind.Wav) ReadWav(file);
            else if (kind == Kind.Flac) ReadFlac(file, 0);
            else CleanMp4(file);
        }
        AddWarning("Watch or listen to it first. This removes hidden details, not what you can see or hear.");
    }

    public override string CleanExtension => kind == Kind.Mp3 ? ".mp3" : kind == Kind.Wav ? ".wav" : kind == Kind.Flac ? ".flac" : Path.GetExtension(source).ToLowerInvariant();

    protected override void Write(string path, Action<string> progress, CancellationToken cancel)
    {
        // What to keep was worked out when the file was opened, so it only fits that version of the file
        var details = new FileInfo(source);
        if (details.Exists && (details.Length != openedSize || details.LastWriteTimeUtc != openedTime)) throw new InvalidDataException("This file changed since you opened it. Remove it from the list and open it again.");
        using (var input = File.OpenRead(source))
        using (var output = new FileStream(path, FileMode.Create, FileAccess.ReadWrite))
        {
            var pieces = kind == Kind.Mp4 ? new List<Piece> { new Piece { Length = input.Length } } : keep;
            long total = Math.Max(1, pieces.Sum(piece => piece.Length)), done = 0;
            if (kind == Kind.Wav) WriteText(output, "RIFF\0\0\0\0WAVE");
            if (kind == Kind.Flac) WriteText(output, "fLaC");
            var buffer = new byte[1 << 20];
            int patch = 0;
            for (int i = 0; i < pieces.Count; i++)
            {
                long pieceStart = output.Position;
                input.Position = pieces[i].Start;
                for (long left = pieces[i].Length; left > 0;)
                {
                    cancel.ThrowIfCancellationRequested();
                    int count = input.Read(buffer, 0, (int)Math.Min(left, buffer.Length));
                    if (count == 0) throw new InvalidDataException("The file ended early.");

                    // Make the planned changes before anything is written, so private data never reaches the new file
                    long at = input.Position - count;
                    while (patch < patches.Count && patches[patch].Start + patches[patch].Length <= at) patch++;
                    for (int next = patch; next < patches.Count && patches[next].Start < at + count; next++)
                    {
                        long from = Math.Max(at, patches[next].Start), to = Math.Min(at + count, patches[next].Start + patches[next].Length);
                        if (patches[next].Data == null) Array.Clear(buffer, (int)(from - at), (int)(to - from));
                        else Array.Copy(patches[next].Data, from - patches[next].Start, buffer, from - at, to - from);
                    }
                    output.Write(buffer, 0, count);
                    left -= count;
                    done += count;
                    progress(Name + ": " + done * 100 / total + "%");
                }

                // Every FLAC section says whether it is the last one before the sound
                if (kind == Kind.Flac && i < pieces.Count - 1) { output.Position = pieceStart; int type = output.ReadByte() & 0x7F; output.Position = pieceStart; output.WriteByte((byte)(i == pieces.Count - 2 ? type | 0x80 : type)); output.Position = output.Length; }
                if (kind == Kind.Wav && output.Length % 2 == 1) output.WriteByte(0);
            }
            if (kind == Kind.Wav) { output.Position = 4; output.Write(BitConverter.GetBytes((uint)(output.Length - 8)), 0, 4); }
        }
    }

    // Open the clean copy the same way as an original. There should be nothing left to find.
    protected override string FindProblem(string path)
    {
        string start;
        using (var file = File.OpenRead(path)) start = Latin.GetString(ReadBytes(file, 0, 16));
        using (var again = new MediaFile(path, start))
            return again.kind != kind ? "It could not be read back." : again.Found.Count > 0 ? "It still has: " + string.Join(", ", again.Found) + "." : null;
    }

    // ---------- MP3: tags sit before and after the sound ----------
    void ReadMp3(Stream file)
    {
        long start = 0, end = file.Length;
        while (end - start > 10)
        {
            var head = ReadBytes(file, start, 10);
            if (Latin.GetString(head, 0, 3) != "ID3") break;
            AddFound("Song tags (title, artist, album, cover picture, comments)");
            start += 10 + (head[6] << 21 | head[7] << 14 | head[8] << 7 | head[9]) + ((head[5] & 0x10) != 0 ? 10 : 0);
        }
        if (end - start > 4 && Latin.GetString(ReadBytes(file, start, 4)) == "fLaC")
        {
            // Some programs put MP3 tags in front of a FLAC file
            kind = Kind.Flac;
            ReadFlac(file, start);
            return;
        }
        end = TrimTags(file, start, end);
        KeepSound(file, start, end);
        if (keep.Count == 0) throw new InvalidDataException("No MP3 sound was found in this file.");
        if (keep.Count > 1 || keep[0].Start != start || keep[0].Start + keep[0].Length != end) AddFound("Extra data before, between or after the sound");
    }

    // Tags at the end of a song. Returns where the song really ends.
    long TrimTags(Stream file, long start, long end)
    {
        while (true)
        {
            if (end - start >= 128 && Latin.GetString(ReadBytes(file, end - 128, 3)) == "TAG") { end -= 128; AddFound("Older song tags"); continue; }
            if (end - start >= 32)
            {
                var foot = ReadBytes(file, end - 32, 32);
                if (Latin.GetString(foot, 0, 8) == "APETAGEX")
                {
                    long size = BitConverter.ToUInt32(foot, 12);
                    if (size < 32 || size > end - start) throw new InvalidDataException("The file is damaged.");
                    end -= size + ((foot[23] & 0x80) != 0 ? 32 : 0);
                    AddFound("APE tags");
                    continue;
                }
            }
            return Math.Max(start, end);
        }
    }

    // MP3 sound is a chain of short frames. Follow it and keep only those, so nothing between or after them comes along.
    void KeepSound(Stream file, long start, long end)
    {
        int kindOfSound = -1;
        long position = start, soundEnd = -1;
        while (position + 4 <= end)
        {
            var head = ReadBytes(file, position, 4);
            int size = FrameSize(head), found = head[1] << 8 | head[2] & 0x0C;
            bool good = size > 0 && position + size <= end;

            // Songs joined from different recordings change format partway. Only believe that when several frames in a row agree.
            if (good && kindOfSound >= 0 && found != kindOfSound)
            {
                long at = position;
                for (int i = 0; good && i < FramesToBelieve; i++)
                {
                    var frame = at + 4 <= end ? ReadBytes(file, at, 4) : new byte[4];
                    good = FrameSize(frame) > 0 && (frame[1] << 8 | frame[2] & 0x0C) == found;
                    at += FrameSize(frame);
                }
            }

            // When starting or finding the way back, the next frame has to fit too
            if (good && position != soundEnd && position + size + 4 <= end)
            {
                var next = ReadBytes(file, position + size, 4);
                good = FrameSize(next) > 0 && (next[1] << 8 | next[2] & 0x0C) == found;
            }
            if (!good) { position++; continue; }
            kindOfSound = found;
            if (position == soundEnd) keep[keep.Count - 1] = new Piece { Start = keep[keep.Count - 1].Start, Length = keep[keep.Count - 1].Length + size };
            else keep.Add(new Piece { Start = position, Length = size });
            position = soundEnd = position + size;
        }
    }

    // Kilobits per second for each kind of MPEG sound, from the format's own table
    static readonly int[][] BitRates =
    {
        new[] { 32, 64, 96, 128, 160, 192, 224, 256, 288, 320, 352, 384, 416, 448 }, new[] { 32, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 384 }, new[] { 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320 },
        new[] { 32, 48, 56, 64, 80, 96, 112, 128, 144, 160, 176, 192, 224, 256 }, new[] { 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160 }, new[] { 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160 }
    };

    // Bytes in the frame that starts with these four, or 0 if they don't start one
    static int FrameSize(byte[] head)
    {
        int version = head[1] >> 3 & 3, layer = 4 - (head[1] >> 1 & 3), rate = head[2] >> 4, speed = head[2] >> 2 & 3, extra = head[2] >> 1 & 1;
        if (head[0] != 0xFF || head[1] < 0xE0 || version == 1 || layer == 4 || rate == 0 || rate == 15 || speed == 3) return 0;
        int bits = BitRates[(version == 3 ? 0 : 3) + layer - 1][rate - 1] * 1000, samples = new[] { 44100, 48000, 32000 }[speed] / (version == 3 ? 1 : version == 2 ? 2 : 4);
        return layer == 1 ? (12 * bits / samples + extra) * 4 : (layer == 3 && version != 3 ? 72 : 144) * bits / samples + extra;
    }

    // ---------- WAV: a list of named parts ----------
    void ReadWav(Stream file)
    {
        for (long position = 12; position + 8 <= file.Length;)
        {
            var head = ReadBytes(file, position, 8);
            string name = Latin.GetString(head, 0, 4);
            long length = Math.Min(BitConverter.ToUInt32(head, 4), file.Length - position - 8);
            if (name == "data" && length == 0 && position + 8 < file.Length) throw new InvalidDataException("This recording was not finished properly, so its sound can't be told apart from other data. Open it in an audio editor, save it again, then open that here.");
            if (WavParts.Contains(name)) keep.Add(new Piece { Start = position, Length = 8 + length });
            else AddFound("Extra part \"" + Printable(name) + "\" (names, dates or notes)");
            position += 8 + length + length % 2;
            if (position < file.Length && position + 8 > file.Length) AddFound("Leftover data after the sound");
        }
        if (keep.Count < 2) throw new InvalidDataException("No sound was found in this file.");
    }

    // ---------- FLAC: sections before the sound ----------
    void ReadFlac(Stream file, long start)
    {
        long position = start + 4;
        for (bool last = false; !last;)
        {
            var head = ReadBytes(file, position, 4);
            last = (head[0] & 0x80) != 0;
            int type = head[0] & 0x7F, length = head[1] << 16 | head[2] << 8 | head[3];
            if (type == 0 || type == 3) keep.Add(new Piece { Start = position, Length = 4 + length });
            else AddFound(type == 4 ? "Song tags (title, artist, album)" : type == 6 ? "Cover picture" : "Extra data sections");
            position += 4 + length;
        }
        keep.Add(new Piece { Start = position, Length = TrimTags(file, position, file.Length) - position });
    }

    // ---------- MP4 and MOV: nested boxes. Tags are blanked in place so the video data doesn't move. ----------
    void CleanMp4(Stream file)
    {
        var top = ReadBoxes(file, 0, file.Length);
        if (!top.Any(box => box.Name == "moov")) throw new InvalidDataException("The video is incomplete or damaged.");
        inFragments = top.Any(box => box.Name == "moof");
        CleanGaps(file, top);
        foreach (var movie in top.Where(box => box.Name == "moov"))
            foreach (var track in ReadBoxes(file, movie.Body, movie.End).Where(box => box.Name == "trak" && TrackKind(file, box) == "vide")) CleanFrames(file, track);
        foreach (var box in top)
            if (!VideoTopLevel.Contains(box.Name)) Blank(file, box);
            else if (box.Name == "moov" || box.Name == "moof")
            {
                FindTrims(file, box);
                FindExtraTracks(file, box);
                foreach (var track in ReadBoxes(file, box.Body, box.End).Where(part => part.Name == "trak")) CleanFormatParts(file, track);
                CleanFolder(file, box, 0);
            }
        SortPatches();
    }

    void CleanFolder(Stream file, Box folder, int depth)
    {
        if (depth > DeepestFolder) throw new InvalidDataException("The video is damaged.");
        foreach (var box in ReadBoxes(file, folder.Body, folder.End))
        {
            if (box.Name == "cmov") throw new InvalidDataException("This older kind of compressed video isn't supported.");
            if (box.Name == "trak" && IsDataTrack(file, box))
            {
                BlankSamples(file, box);
                Blank(file, box);
            }
            else if (VideoTags.Contains(box.Name)) Blank(file, box);
            else if (box.Name == "mvhd" || box.Name == "tkhd" || box.Name == "mdhd")
            {
                // Created and changed dates come right after the version number
                int size = ReadBytes(file, box.Body, 1)[0] == 1 ? 16 : 8;
                if (ReadBytes(file, box.Body + 4, size).Any(value => value != 0)) { AddFound("Dates it was recorded and changed"); Zero(file, box.Body + 4, size); }
            }
            else if (box.Name == "hdlr")
            {
                // The name of the device's recording software follows the first 24 bytes
                long size = box.End - box.Body - 24;
                if (size > 0 && ReadBytes(file, box.Body + 24, (int)size).Any(value => value != 0)) { AddFound("Name of the recording software"); Zero(file, box.Body + 24, size); }
            }
            else if (box.Name == "tref")
            {
                // Timecode tracks are removed, so nothing may point to one. Zero means "no track".
                foreach (var link in ReadBoxes(file, box.Body, box.End).Where(link => link.Name == "tmcd")) Zero(file, link.Body, link.End - link.Body);
            }
            else if (box.Name == "stsd") CleanFormats(file, box);
            else if (box.Name == "dref") CleanPaths(file, box);
            else if (VideoFolders.Contains(box.Name)) CleanFolder(file, box, depth + 1);
            else if (!VideoParts.Contains(box.Name)) Blank(file, box);
        }
    }

    // Each video format entry has room for a 32-byte name, which action cameras fill with their brand
    void CleanFormats(Stream file, Box formats)
    {
        foreach (var entry in ReadBoxes(file, formats.Body + 8, formats.End))
        {
            if (entry.End - entry.Start < 86 || Number(file, entry.Start + 48, 2) != 1 || Number(file, entry.Start + 36, 4) != 0x00480000) continue;
            if (ReadBytes(file, entry.Start + 50, 32).All(value => value == 0)) continue;
            AddFound("Name of the recording software");
            Zero(file, entry.Start + 50, 32);
        }
    }

    // A sound or video format can hold smaller parts. Songs from the iTunes Store keep the buyer's name in one called "pinf".
    void CleanFormatParts(Stream file, Box track)
    {
        string kindOfTrack = TrackKind(file, track);
        var formats = Find(file, track, "mdia", "minf", "stbl", "stsd");
        if (formats.Name == null || kindOfTrack != "soun" && kindOfTrack != "vide") return;
        foreach (var entry in ReadBoxes(file, formats.Body + 8, formats.End))
        {
            // Older QuickTime sound formats have a longer description before the parts start
            long start = entry.Start + 86;
            if (kindOfTrack == "soun")
            {
                long version = entry.End - entry.Start < 36 || Number(file, formats.Body, 1) != 0 ? 0 : Number(file, entry.Start + 16, 2);
                start = entry.Start + (version == 1 ? 52 : version == 2 ? 72 : 36);
            }
            if (start >= entry.End) continue;
            List<Box> inside;
            try { inside = ReadBoxes(file, start, entry.End); }
            catch (InvalidDataException) { AddWarning("The description of the " + (kindOfTrack == "soun" ? "sound" : "video") + " format could not be read, so it was kept as it is. It can hold a name."); continue; }
            foreach (var part in inside.Where(part => VideoTags.Contains(part.Name) || part.Name == "pinf")) Blank(file, part);
        }
    }

    // A track says which file it plays from. That can be a full path, even when the answer is "this one".
    void CleanPaths(Stream file, Box paths)
    {
        foreach (var entry in ReadBoxes(file, paths.Body + 8, paths.End))
        {
            long start = entry.Body + 4;
            if (start >= entry.End || IsZero(file, start, entry.End)) continue;
            if ((Number(file, entry.Body, 4) & 1) == 0) throw new InvalidDataException("This video plays from another file on your computer. Export it as one complete video, then open that here.");
            AddFound("Folder path of the original recording");
            Zero(file, start, entry.End - start);
        }
    }

    // Trimming on a phone can keep the whole recording and only tell the player to skip part of it
    void FindTrims(Stream file, Box movie)
    {
        var header = Find(file, movie, "mvhd");
        if (header.Name == null) return;
        double movieSpeed = Number(file, header.Body + (Number(file, header.Body, 1) == 1 ? 20 : 12), 4), longest = 0;
        foreach (var track in ReadBoxes(file, movie.Body, movie.End).Where(box => box.Name == "trak" && !IsDataTrack(file, box)))
        {
            Box media = Find(file, track, "mdia", "mdhd"), edits = Find(file, track, "edts", "elst");
            if (media.Name == null || edits.Name == null) continue;
            bool big = Number(file, media.Body, 1) == 1, bigEdits = Number(file, edits.Body, 1) == 1;
            double speed = Number(file, media.Body + (big ? 20 : 12), 4), recorded = Number(file, media.Body + (big ? 24 : 16), big ? 8 : 4), played = 0;
            int size = bigEdits ? 8 : 4;
            long count = Number(file, edits.Body + 4, 4);
            for (long i = 0; i < count; i++)
            {
                long at = edits.Body + 8 + i * (size * 2 + 4);
                if (at + size * 2 + 4 > edits.End) throw new InvalidDataException("The video is damaged.");
                bool pause = ReadBytes(file, at + size, size).All(value => value == 0xFF);
                long rate = Number(file, at + size * 2, 4);
                if (!pause) played += Number(file, at, size) * (rate == 0 ? 1 : rate / 65536.0);
            }
            if (speed > 0 && movieSpeed > 0 && played > 0) longest = Math.Max(longest, recorded / speed - played / movieSpeed);
        }
        if (longest >= ShortestTrim && longest < 1e6) AddWarning("About " + Math.Round(longest) + " seconds were trimmed off, but they are STILL IN THE FILE. Players only skip them. Export it as a new video from a video editor, then open that here.");
    }

    // Most players only play one sound track and one video track, so listening once can miss the rest
    void FindExtraTracks(Stream file, Box movie)
    {
        foreach (var kindOfTrack in new Dictionary<string, string> { { "soun", "sound" }, { "vide", "video" } })
        {
            var tracks = ReadBoxes(file, movie.Body, movie.End).Where(box => box.Name == "trak" && TrackKind(file, box) == kindOfTrack.Key).ToList();
            bool off = tracks.Select(track => Find(file, track, "tkhd")).Any(header => header.Name != null && (ReadBytes(file, header.Body + 3, 1)[0] & 1) == 0);
            if (tracks.Count > 1) AddWarning("This file has " + tracks.Count + " " + kindOfTrack.Value + " tracks. Most players only play the first, and the others are STILL IN THE FILE. Export it with one " + kindOfTrack.Value + " track from a video editor, then open that here.");
            else if (off) AddWarning("The " + kindOfTrack.Value + " track is switched off, so players may skip it, but it is STILL IN THE FILE. Export it as a new video from a video editor, then open that here.");
        }
    }

    // Some phones and action cameras record location and motion as an extra invisible track
    bool IsDataTrack(Stream file, Box track)
    {
        string kindOfTrack = TrackKind(file, track);
        return kindOfTrack != "" && (!VideoTracks.Contains(kindOfTrack) || HoldsLocation(file, track));
    }

    // Blank what an invisible track recorded, which is stored among the video data
    void BlankSamples(Stream file, Box track)
    {
        string kindOfTrack = TrackKind(file, track);
        AddFound(TextTracks.Contains(kindOfTrack) ? "Subtitles that record the location" : kindOfTrack == "tmcd" ? "Timecode (can hold a clip name and the time of recording)" : "Invisible data track (can hold location and motion)");
        if (inFragments) throw new InvalidDataException("This video has an invisible data track, stored in a way that can't be removed safely. Export it as a new video from a video editor, then open that here.");
        var samples = Samples(file, track);
        if (samples == null) throw new InvalidDataException("An invisible data track could not be read, so it can't be removed safely.");
        foreach (var piece in samples) Zero(file, piece.Start, piece.Length);
    }

    // Where a track keeps its sound, pictures or text in the file, or null if that can't be worked out
    static List<Piece> Samples(Stream file, Box track)
    {
        Box sizes = Find(file, track, "mdia", "minf", "stbl", "stsz"), groups = Find(file, track, "mdia", "minf", "stbl", "stsc");
        Box near = Find(file, track, "mdia", "minf", "stbl", "stco"), far = Find(file, track, "mdia", "minf", "stbl", "co64"), chunks = near.Name != null ? near : far;
        if (sizes.Name == null || groups.Name == null || chunks.Name == null) return null;
        byte[] size = ReadBytes(file, sizes.Body, (int)(sizes.End - sizes.Body)), run = ReadBytes(file, groups.Body, (int)(groups.End - groups.Body)), place = ReadBytes(file, chunks.Body, (int)(chunks.End - chunks.Body));
        int width = near.Name != null ? 4 : 8;
        if (size.Length < 12 || run.Length < 8 || place.Length < 8) return null;
        long fixedSize = Number(size, 4, 4), count = Number(size, 8, 4), runs = Number(run, 4, 4), places = Number(place, 4, 4), sample = 0, group = 0;
        if (run.Length < 8 + runs * 12 || place.Length < 8 + places * width || fixedSize == 0 && size.Length < 12 + count * 4 || runs == 0 && places > 0) return null;
        if (fixedSize > 0 && fixedSize < SoundSize(file, track)) return null;
        var pieces = new List<Piece>();
        for (long chunk = 1; chunk <= places; chunk++)
        {
            while (group + 1 < runs && Number(run, 8 + (group + 1) * 12, 4) <= chunk) group++;
            long inChunk = Math.Min(Number(run, 8 + group * 12 + 4, 4), count - sample), length = 0;
            if (fixedSize > 0) length = inChunk * fixedSize;
            else for (long i = 0; i < inChunk; i++) length += Number(size, 12 + (sample + i) * 4, 4);
            sample += inChunk;
            long start = Number(place, 8 + (chunk - 1) * width, width);
            if (start < 0 || start + length > file.Length) throw new InvalidDataException("The video is incomplete or damaged.");
            pieces.Add(new Piece { Start = start, Length = length });
        }
        return pieces;
    }

    // Bytes in one moment of uncompressed sound. Some old recordings give a smaller number, which can't be trusted to find the sound.
    static long SoundSize(Stream file, Box track)
    {
        var formats = Find(file, track, "mdia", "minf", "stbl", "stsd");
        if (TrackKind(file, track) != "soun" || formats.Name == null || formats.End - formats.Body < 36) return 0;
        return Number(file, formats.Body + 8 + 24, 2) * Number(file, formats.Body + 8 + 26, 2) / 8;
    }

    static string TrackKind(Stream file, Box track)
    {
        var handler = Find(file, track, "mdia", "hdlr");
        return handler.Name == null ? "" : Latin.GetString(ReadBytes(file, handler.Body + 8, 4));
    }

    // Drones can write their position as subtitles, which most players leave off
    bool HoldsLocation(Stream file, Box track)
    {
        if (!TextTracks.Contains(TrackKind(file, track))) return false;
        var samples = inFragments ? null : Samples(file, track);
        int places = 0, words = 0;
        foreach (var piece in samples ?? new List<Piece>())
        {
            string text = Latin.GetString(ReadBytes(file, piece.Start, (int)Math.Min(piece.Length, MostText)));
            if (Regex.IsMatch(text, LocationText)) places++;
            else if (Regex.IsMatch(text, @"\w{2}")) words++;
        }

        // One mention of a place is ordinary speech. A log has one nearly every time.
        if (places > words) return true;
        AddWarning("This video has a text track, such as subtitles or chapter names. It was kept, and it can hold private words or a location. Turn on subtitles in your player to read it.");
        return false;
    }

    // The common video formats (H.264 and H.265) have room for notes inside every frame. Newer Tesla dashcams keep location there.
    void CleanFrames(Stream file, Box track)
    {
        var formats = Find(file, track, "mdia", "minf", "stbl", "stsd");
        if (formats.Name == null) return;
        foreach (var entry in ReadBoxes(file, formats.Body + 8, formats.End))
        {
            var setup = entry.End - entry.Start <= 86 ? new Box() : ReadBoxes(file, entry.Start + 86, entry.End).FirstOrDefault(box => box.Name == "avcC" || box.Name == "hvcC");
            bool newer = setup.Name == "hvcC";
            var chunks = setup.Name == null || inFragments ? null : Samples(file, track);
            if (chunks == null || setup.End - setup.Body < (newer ? 23 : 7))
            {
                AddWarning("This app can't look for notes inside the frames of this kind of video (" + Printable(entry.Name) + "). Some dashcams keep location there. To be sure, export it as a new H.264 video from a video editor, then open that here.");
                continue;
            }
            int width = (ReadBytes(file, setup.Body + (newer ? 21 : 4), 1)[0] & 3) + 1;
            bool readable = chunks.All(chunk => CleanNotes(file, chunk.Start, chunk.Start + chunk.Length, width, newer));

            // H.265 can keep the same notes in its setup too
            if (newer)
            {
                long position = setup.Body + 23;
                for (int lists = ReadBytes(file, setup.Body + 22, 1)[0]; lists > 0 && position + 3 <= setup.End; lists--)
                {
                    long count = Number(file, position + 1, 2), end = position + 3;
                    for (; count > 0 && end + 2 <= setup.End; count--) end += 2 + Number(file, end, 2);
                    if (end > setup.End) { readable = false; break; }
                    readable &= CleanNotes(file, position + 3, end, 2, true);
                    position = end;
                }
            }
            if (!readable) AddWarning("Some frames of this video could not be read, so notes inside them were kept. Some dashcams keep location there. To be sure, export it as a new video from a video editor, then open that here.");
        }
    }

    // Walk through the units of a stretch of video. Each one starts with its length. Returns false if they don't add up.
    bool CleanNotes(Stream file, long position, long end, int width, bool newer)
    {
        int header = newer ? 2 : 1;
        while (position < end)
        {
            if (position + width > end) return false;
            long length = Number(file, position, width);
            position += width;
            if (position + length > end) return false;
            if (length > header)
            {
                int first = ReadBytes(file, position, 1)[0], type = newer ? first >> 1 & 0x3F : first & 0x1F;
                if (newer ? type == 39 || type == 40 : type == 6)
                {
                    if (length > LargestNote) return false;
                    byte[] unit = ReadBytes(file, position, (int)length), clean = WithoutNotes(unit, header);
                    if (clean != null)
                    {
                        patches.Add(new Patch { Start = position, Length = length, Data = clean });
                        AddFound("Notes hidden inside the video frames (camera or software details, and location on some dashcams)");
                    }
                }
            }
            position += length;
        }
        return true;
    }

    // Rebuild one unit of notes at the same size, with free-form notes swapped for the format's own filler. Returns null when it has none.
    byte[] WithoutNotes(byte[] unit, int header)
    {
        // The format slips in a 3 after two zeros, which isn't part of the note
        var plain = new List<byte>();
        for (int i = header, zeros = 0; i < unit.Length; i++)
        {
            if (zeros >= 2 && unit[i] == 3) { zeros = 0; continue; }
            zeros = unit[i] == 0 ? zeros + 1 : 0;
            plain.Add(unit[i]);
        }
        var kept = new List<byte>();
        bool found = false, whole = true;

        // The notes end with a 0x80 that only has zeros after it
        int last = plain.FindLastIndex(value => value != 0);
        for (int at = 0; at < plain.Count && !(plain[at] == 0x80 && at == last);)
        {
            int start = at, type = 0, size = 0;
            while (at < plain.Count && plain[at] == 0xFF) { type += 255; at++; }
            if (at < plain.Count) type += plain[at++];
            while (at < plain.Count && plain[at] == 0xFF) { size += 255; at++; }
            if (at < plain.Count) size += plain[at++];
            if (at + size > plain.Count) { found = true; whole = false; break; }

            // Type 5 is anything a maker likes. Type 4 is too, except for the brightness details that HDR10+ screens use.
            bool brightness = type == 4 && size > 6 && plain[at] == 0xB5 && plain[at + 1] == 0 && plain[at + 2] == 0x3C && plain[at + 3] == 0 && plain[at + 4] == 1 && plain[at + 5] == 4;

            // Closed captions are stored the same way, and people read those
            bool captions = type == 4 && size > 7 && plain[at] == 0xB5 && plain[at + 1] == 0 && plain[at + 2] == 0x31 && plain[at + 3] == 'G' && plain[at + 4] == 'A' && plain[at + 5] == '9' && plain[at + 6] == '4' && plain[at + 7] == 3;
            if (captions) AddWarning("This video has closed captions. They were kept, and can hold private words. Turn on captions in your player to read them.");
            if (type == 5 || type == 4 && !brightness && !captions) found = true;
            else kept.AddRange(plain.GetRange(start, at + size - start));
            at += size;
        }
        if (!found) return null;
        byte[] result = whole ? Fill(unit, header, kept) : null;
        return result ?? Fill(unit, header, new List<byte>()) ?? unit.Take(header).Concat(Enumerable.Repeat((byte)0xFF, unit.Length - header)).ToArray();
    }

    // Header, filler, the notes to keep, then an end mark, at exactly the old length. Returns null if it can't be made to fit.
    static byte[] Fill(byte[] unit, int header, List<byte> kept)
    {
        int room = unit.Length - header - 1 - Escape(kept).Count;
        var body = new List<byte>();
        while (room > 0)
        {
            // Lengths take one extra byte for every 255, so one size in each 257 needs a small piece first
            int size = room - 2 - (room - 2) / 256;
            if (size < 0) return null;
            if (2 + size / 255 + size != room) size = 1;
            body.Add(3);
            for (int left = size; ; left -= 255) { if (left < 255) { body.Add((byte)left); break; } body.Add(255); }
            body.AddRange(Enumerable.Repeat((byte)0xFF, size));
            room -= 2 + size / 255 + size;
        }
        body.AddRange(kept);
        body.Add(0x80);
        var result = unit.Take(header).Concat(Escape(body)).ToArray();
        return result.Length == unit.Length ? result : null;
    }

    static List<byte> Escape(List<byte> plain)
    {
        var result = new List<byte>();
        int zeros = 0;
        foreach (byte value in plain)
        {
            if (zeros >= 2 && value <= 3) { result.Add(3); zeros = 0; }
            result.Add(value);
            zeros = value == 0 ? zeros + 1 : 0;
        }
        return result;
    }

    // Everything in the video data that no track uses. Dashcams keep location records there, and editors leave old recordings.
    void CleanGaps(Stream file, List<Box> top)
    {
        var used = new List<Piece>();
        foreach (var movie in top.Where(box => box.Name == "moov"))
            foreach (var track in ReadBoxes(file, movie.Body, movie.End).Where(box => box.Name == "trak"))
            {
                var samples = inFragments || Find(file, track, "mdia", "minf", "stbl", "saio").Name != null ? null : Samples(file, track);
                if (samples == null) { AddWarning("The way this video is stored means the space between its sound and pictures could not be checked. Some dashcams keep location there. To be sure, export it as a new video from a video editor, then open that here."); return; }
                used.AddRange(samples);
            }
        used.Sort((a, b) => a.Start.CompareTo(b.Start));
        foreach (var data in top.Where(box => box.Name == "mdat"))
        {
            long position = data.Body;
            foreach (var piece in used.Where(piece => piece.Start + piece.Length > data.Body && piece.Start < data.End).Concat(new[] { new Piece { Start = data.End } }))
            {
                if (piece.Start > position && !IsZero(file, position, piece.Start))
                {
                    AddFound("Data between the sound and pictures that no player shows (dashcams keep location there)");
                    Zero(file, position, piece.Start - position);
                }
                position = Math.Max(position, piece.Start + piece.Length);
            }
        }
    }

    // Turn a box into empty filler of the same size
    void Blank(Stream file, Box box)
    {
        bool filler = box.Name == "free" || box.Name == "skip";
        if (filler && IsZero(file, box.Body, box.End)) return;
        if (box.Name != "trak") AddFound(filler ? "Leftover data in unused space" : box.Name == "udta" || box.Name == "meta" ? "Tags (can include GPS location, phone model and title)" : "Extra data \"" + Printable(box.Name) + "\"");
        patches.Add(new Patch { Start = box.Start + 4, Length = 4, Data = Latin.GetBytes("free") });
        Zero(file, box.Body, box.End - box.Body);
    }

    static List<Box> ReadBoxes(Stream file, long position, long end)
    {
        var boxes = new List<Box>();
        while (position + 8 <= end)
        {
            long size = Number(file, position, 4), body = position + 8;
            string name = Latin.GetString(ReadBytes(file, position + 4, 4));
            if (size == 1) { size = Number(file, position + 8, 8); body += 8; }
            if (size == 0) size = end - position;
            if (size < body - position || position + size > end) throw new InvalidDataException("The video is incomplete or damaged.");
            boxes.Add(new Box { Name = name, Start = position, Body = body, End = position + size });
            position += size;
        }

        // Folders may end with four zero bytes. Anything longer is not part of the format.
        if (end - position > 0 && ReadBytes(file, position, (int)(end - position)).Any(value => value != 0)) throw new InvalidDataException("The video has unexpected data at the end.");
        return boxes;
    }

    static Box Find(Stream file, Box box, params string[] path)
    {
        foreach (string name in path)
        {
            box = ReadBoxes(file, box.Body, box.End).FirstOrDefault(child => child.Name == name);
            if (box.Name == null) return box;
        }
        return box;
    }

    static long Number(byte[] data, long position, int size) { long value = 0; for (int i = 0; i < size; i++) value = value << 8 | data[position + i]; return value; }
    static long Number(Stream file, long position, int size) => ReadBytes(file, position, size).Aggregate(0L, (value, part) => value << 8 | part);

    static byte[] ReadBytes(Stream file, long position, int count)
    {
        var bytes = new byte[count];
        file.Position = position;
        for (int done = 0; done < count;)
        {
            int got = file.Read(bytes, done, count - done);
            if (got == 0) throw new InvalidDataException("The file is incomplete or damaged.");
            done += got;
        }
        return bytes;
    }

    static bool IsZero(Stream file, long start, long end)
    {
        for (; start < end; start += 65536) if (ReadBytes(file, start, (int)Math.Min(65536, end - start)).Any(value => value != 0)) return false;
        return true;
    }

    void Zero(Stream file, long start, long length)
    {
        if (start < 0 || length < 0 || start + length > file.Length) throw new InvalidDataException("The video is damaged.");
        if (length > 0) patches.Add(new Patch { Start = start, Length = length });
    }

    // Put the planned changes in order, with no overlaps
    void SortPatches()
    {
        var sorted = new List<Patch>();
        long end = 0;
        foreach (var patch in patches.OrderBy(patch => patch.Start))
        {
            long skip = Math.Max(0, end - patch.Start);
            if (skip >= patch.Length) continue;
            sorted.Add(new Patch { Start = patch.Start + skip, Length = patch.Length - skip, Data = patch.Data == null ? null : patch.Data.Skip((int)skip).ToArray() });
            end = patch.Start + patch.Length;
        }
        patches.Clear();
        patches.AddRange(sorted);
    }

    static void WriteText(Stream file, string text) => file.Write(Latin.GetBytes(text), 0, text.Length);
    static string Printable(string name) => new string(name.Select(letter => letter > 31 && letter < 127 ? letter : '?').ToArray());
}
