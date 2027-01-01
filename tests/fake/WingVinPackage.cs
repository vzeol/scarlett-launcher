// Paquet WingVIn factice, au format du vrai (liste, parties compressees, morceaux), et son petit serveur local.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

public sealed class WingVinPackage
{
    const int PieceSize = 4 << 20;
    public readonly Dictionary<string, byte[]> Served = new();
    public readonly List<string> Asked = new(); // noms demandes, dans l'ordre
    public byte[] List { get; private set; }

    public static string Hex(byte[] data) { using var sha = SHA256.Create(); return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant(); }
    public string ListSha256 => Hex(List);

    // Une partie par groupe de fichiers. Les chemins s'ecrivent avec « / ».
    public WingVinPackage(string version, params Dictionary<string, byte[]>[] parts)
    {
        var text = $"pengvin-update 1\nserial 1\nversion {version}\nnote une note\n";
        foreach (var files in parts)
        {
            var m = new MemoryStream();
            using (var z = new DeflateStream(m, CompressionMode.Compress, true)) foreach (var f in files) z.Write(f.Value, 0, f.Value.Length);
            var data = m.ToArray(); var name = Hex(data);
            int pieces = (data.Length + PieceSize - 1) / PieceSize;
            text += $"part {name} {data.Length}\n" + (pieces > 1 ? $"pieces {pieces}\n" : "");
            foreach (var f in files) text += $"file {Hex(f.Value)} {f.Value.Length} {f.Key}\n";
            for (int i = 0; i < pieces; i++) Served[pieces > 1 ? name + "." + i : name] = data.Skip(i * PieceSize).Take(PieceSize).ToArray();
        }
        List = Encoding.UTF8.GetBytes(text + "sig 00\n");
        Served["update.txt"] = List;
    }

    // Sert les fichiers jusqu'a la fin du programme. Renvoie l'adresse du dossier.
    public string Serve()
    {
        var l = new TcpListener(IPAddress.Loopback, 0); l.Start();
        _ = Task.Run(() => { while (true) { var c = l.AcceptTcpClient(); _ = Task.Run(() => Answer(c)); } });
        return "http://127.0.0.1:" + ((IPEndPoint)l.LocalEndpoint).Port + "/";
    }
    void Answer(TcpClient client)
    {
        using (client)
            try
            {
                var s = client.GetStream(); var buffer = new byte[8192]; int n = s.Read(buffer, 0, buffer.Length);
                var name = Encoding.ASCII.GetString(buffer, 0, n).Split(' ')[1].TrimStart('/');
                lock (Asked) Asked.Add(name);
                bool found = Served.TryGetValue(name, out var body); body ??= new byte[0];
                var h = Encoding.ASCII.GetBytes($"HTTP/1.1 {(found ? "200 OK" : "404 Not Found")}\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
                s.Write(h, 0, h.Length); s.Write(body, 0, body.Length);
            }
            catch (IOException) { }
    }
}
