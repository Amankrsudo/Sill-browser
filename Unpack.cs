// Checking and unpacking a downloaded extension. Nothing in a package is trusted until it is checked here.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;

partial class Browser
{
    const long MostDownload = 100L * 1024 * 1024;
    const long MostOneFile = 100L * 1024 * 1024;
    const long MostUnpacked = 512L * 1024 * 1024;   // Adblock Plus alone is over 300 MB
    const int MostEntries = 10000;
    const int MostPathLength = 240;

    // A CRX3 is "Cr24", the version, a header holding signatures, then a normal zip. The extension's id is
    // made from the developer's public key, so a good signature by that key proves the package is the one asked for.
    static void UnpackCrx(string crx, string folder, string id)
    {
        string zip = crx + ".zip";
        using (FileStream input = File.OpenRead(crx))
        {
            byte[] start = new byte[12];
            if (input.ReadAtLeast(start, 12, false) < 12 || start[0] != 'C' || start[1] != 'r' || start[2] != '2' || start[3] != '4'
                || BitConverter.ToInt32(start, 4) != 3) throw new Exception("That file is not a CRX package.");
            int length = BitConverter.ToInt32(start, 8);
            if (length <= 0 || length > 1024 * 1024 || 12 + length >= input.Length) throw new Exception("That file is not a CRX package.");
            byte[] header = new byte[length];
            input.ReadExactly(header);
            CheckSignature(header, input, id);
            input.Position = 12 + length;
            using (FileStream output = File.Create(zip)) input.CopyTo(output);
        }
        using (FileStream data = File.OpenRead(zip)) ExtractZip(data, folder);
        CheckManifest(folder);
    }

    static void CheckSignature(byte[] header, Stream archive, string id)
    {
        List<KeyValuePair<int, byte[]>> fields = Fields(header);
        byte[] signed = null;
        foreach (KeyValuePair<int, byte[]> f in fields) if (f.Key == 10000) signed = f.Value;
        if (signed != null)
            foreach (KeyValuePair<int, byte[]> f in fields)
            {
                if (f.Key != 2 && f.Key != 3) continue;   // 2 is an RSA proof, 3 an ECDSA proof
                byte[] key = null, signature = null;
                foreach (KeyValuePair<int, byte[]> part in Fields(f.Value))
                {
                    if (part.Key == 1) key = part.Value;
                    if (part.Key == 2) signature = part.Value;
                }
                if (key == null || signature == null || KeyId(key) != id) continue;

                using (IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
                {
                    hash.AppendData(System.Text.Encoding.ASCII.GetBytes("CRX3 SignedData\0"));
                    hash.AppendData(BitConverter.GetBytes(signed.Length));
                    hash.AppendData(signed);
                    archive.Position = 12 + header.Length;
                    byte[] part = new byte[81920];
                    int got;
                    while ((got = archive.Read(part, 0, part.Length)) > 0) hash.AppendData(part, 0, got);
                    byte[] digest = hash.GetHashAndReset();
                    int used;
                    if (f.Key == 2)
                        using (RSA rsa = RSA.Create())
                        {
                            rsa.ImportSubjectPublicKeyInfo(key, out used);
                            if (rsa.VerifyHash(digest, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)) return;
                        }
                    else
                        using (ECDsa ec = ECDsa.Create())
                        {
                            ec.ImportSubjectPublicKeyInfo(key, out used);
                            if (ec.VerifyHash(digest, signature, DSASignatureFormat.Rfc3279DerSequence)) return;
                        }
                }
            }
        throw new Exception("The package is not signed by that extension's developer.");
    }

    // an extension id is the first 16 bytes of the key's SHA-256, written with the letters a to p
    static string KeyId(byte[] key)
    {
        byte[] hash = SHA256.HashData(key);
        char[] id = new char[32];
        for (int i = 0; i < 16; i++)
        {
            id[i * 2] = (char)('a' + (hash[i] >> 4));
            id[i * 2 + 1] = (char)('a' + (hash[i] & 15));
        }
        return new string(id);
    }

    // just enough of protobuf to read a CRX header: the number and bytes of each length-delimited field
    static List<KeyValuePair<int, byte[]>> Fields(byte[] data)
    {
        List<KeyValuePair<int, byte[]>> found = new List<KeyValuePair<int, byte[]>>();
        int at = 0;
        while (at < data.Length)
        {
            ulong tag = Varint(data, ref at);
            if ((tag & 7) != 2) throw new Exception("That file is not a CRX package.");
            ulong length = Varint(data, ref at);
            if (length > (ulong)(data.Length - at)) throw new Exception("That file is not a CRX package.");
            byte[] value = new byte[(int)length];
            Array.Copy(data, at, value, 0, value.Length);
            at += value.Length;
            found.Add(new KeyValuePair<int, byte[]>((int)(tag >> 3), value));
        }
        return found;
    }

    static ulong Varint(byte[] data, ref int at)
    {
        ulong value = 0;
        for (int shift = 0; shift < 64 && at < data.Length; shift += 7)
        {
            byte b = data[at++];
            value |= (ulong)(b & 127) << shift;
            if (b < 128) return value;
        }
        throw new Exception("That file is not a CRX package.");
    }

    // Where one entry may be written. A package must not reach outside its own folder, and a name that
    // Windows would quietly change is refused.
    static string InsideFolder(string folder, string name)
    {
        string root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string plain = name.Replace('\\', '/');
        if (plain.EndsWith("/")) plain = plain.Substring(0, plain.Length - 1);
        if (plain.Length > MostPathLength) throw new Exception("The package has a file name that is too long.");
        foreach (string part in plain.Split('/'))
        {
            string stem = part.Split('.')[0].TrimEnd().ToUpperInvariant();
            bool device = stem == "CON" || stem == "PRN" || stem == "AUX" || stem == "NUL" ||
                          (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && char.IsDigit(stem[3]));
            // also covers "..", a full path ("/x", "C:\x", "\\server\x") and hidden streams ("a:b")
            if (part.Length == 0 || part.EndsWith(".") || part.EndsWith(" ") || device || part.IndexOfAny(new char[] { ':', '<', '>', '"', '|', '?', '*' }) >= 0)
                throw new Exception("The package has an unsafe file name.");
            foreach (char c in part) if (c < ' ') throw new Exception("The package has an unsafe file name.");
        }
        string target = Path.GetFullPath(Path.Combine(root, plain.Replace('/', Path.DirectorySeparatorChar)));
        if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new Exception("The package tries to write outside its folder.");
        return target;
    }

    static void ExtractZip(Stream data, string folder, long most = MostUnpacked)
    {
        using (ZipArchive zip = new ZipArchive(data, ZipArchiveMode.Read, true))
        {
            if (zip.Entries.Count > MostEntries) throw new Exception("The package has too many files.");

            // everything is checked before the first file is written
            HashSet<string> files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long claimed = 0, packed = 0;
            foreach (ZipArchiveEntry e in zip.Entries)
            {
                string target = InsideFolder(folder, e.FullName);
                int kind = (e.ExternalAttributes >> 16) & 0xF000;
                if (kind == 0xA000 || (e.ExternalAttributes & 0x400) != 0) throw new Exception("The package contains a link.");
                if (e.FullName.EndsWith("/") || e.FullName.EndsWith("\\")) continue;
                if (!files.Add(target)) throw new Exception("The package has the same file twice.");
                if (e.Length > MostOneFile) throw new Exception("The package has a file that is too large.");
                claimed += e.Length;
                packed += e.CompressedLength;
                if (claimed > most) throw new Exception("The package is too large to unpack.");
            }
            if (claimed > 50L * 1024 * 1024 && claimed / 200 > packed) throw new Exception("The package is packed suspiciously tightly.");
            DriveInfo drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder)));
            if (drive.AvailableFreeSpace < claimed + 200L * 1024 * 1024) throw new Exception("There is not enough free disk space.");

            long total = 0;
            byte[] part = new byte[81920];
            foreach (ZipArchiveEntry e in zip.Entries)
            {
                string target = InsideFolder(folder, e.FullName);
                if (e.FullName.EndsWith("/") || e.FullName.EndsWith("\\")) { Directory.CreateDirectory(target); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                using (Stream input = e.Open())
                using (FileStream output = new FileStream(target, FileMode.CreateNew))
                {
                    // counted while unpacking: the size written in the package cannot be trusted
                    long size = 0;
                    int got;
                    while ((got = input.Read(part, 0, part.Length)) > 0)
                    {
                        size += got;
                        total += got;
                        if (size > MostOneFile || total > most) throw new Exception("The package is too large to unpack.");
                        output.Write(part, 0, got);
                    }
                    if (size != e.Length) throw new Exception("The package is damaged.");
                }
            }
        }
    }

    static void CheckManifest(string folder)
    {
        string file = Path.Combine(folder, "manifest.json");
        if (!File.Exists(file)) throw new Exception("The package has no manifest.");
        if (new FileInfo(file).Length > 4 * 1024 * 1024) throw new Exception("The package's manifest is too large.");
        object m = Json(file);
        object kind = Dig(m, "manifest_version");
        if (Str(m, "name") == "" || Str(m, "version") == "" || !(kind is int) || ((int)kind != 2 && (int)kind != 3))
            throw new Exception("The package's manifest is not valid.");
    }

    // Puts a checked folder where the extension lives. The one already there is moved aside, not deleted,
    // so it can come back. Returns where it went, or "" when there was none.
    static string SwapFolder(string staged, string folder, string aside)
    {
        string old = "";
        if (Directory.Exists(folder)) { Directory.Move(folder, aside); old = aside; }
        try { Directory.Move(staged, folder); }
        catch (Exception) { if (old != "") Directory.Move(old, folder); throw; }
        return old;
    }

    static void RemoveQuietly(string folder)
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
        catch (Exception) { }
    }
}
