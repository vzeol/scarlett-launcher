// Statut Discord (Rich Presence) pendant une partie : parle au client Discord (ou compatible, ex. Serein)
// par son tube local discord-ipc-N. Rien ne sort du PC : c'est le client qui affiche le statut.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ScarlettLauncher
{
    public static class Presence
    {
        // Identifiant de l'application creee sur discord.com/developers (son nom = « Joue à … »).
        public static string ClientId = "1579931701973614664";
        public static bool Available => ClientId != "";

        static NamedPipeClientStream pipe;
        static readonly object gate = new object();

        // Affiche le statut ; state = petite ligne (ex. « larp v1.2.4-amd »). Sans effet si aucun client n'ecoute.
        public static void Start(string state, DateTime since)
        {
            if (!Available) return;
            Task.Run(() =>
            {
                lock (gate)
                {
                    try
                    {
                        Close();
                        for (int i = 0; i < 10 && pipe == null; i++)
                        {
                            var p = new NamedPipeClientStream(".", "discord-ipc-" + i, PipeDirection.InOut, PipeOptions.None);
                            try { p.Connect(300); pipe = p; } catch { p.Dispose(); }
                        }
                        if (pipe == null) return;
                        Send(0, new Dictionary<string, object> { ["v"] = 1, ["client_id"] = ClientId });
                        LastReply = "ready: " + Read() + " | "; // READY
                        var activity = new Dictionary<string, object>
                        {
                            ["details"] = "En jeu",
                            ["timestamps"] = new Dictionary<string, object> { ["start"] = new DateTimeOffset(since).ToUnixTimeSeconds() },
                            ["buttons"] = new object[] { new Dictionary<string, object> { ["label"] = "Scarlett Launcher", ["url"] = "https://github.com/vzeol/scarlett-launcher" } },
                        };
                        if (!string.IsNullOrEmpty(state)) activity["state"] = state;
                        Send(1, new Dictionary<string, object>
                        {
                            ["cmd"] = "SET_ACTIVITY",
                            ["args"] = new Dictionary<string, object> { ["pid"] = Process.GetCurrentProcess().Id, ["activity"] = activity },
                            ["nonce"] = Guid.NewGuid().ToString(),
                        });
                        LastReply += "set: " + Read();
                    }
                    catch (Exception e) { LastReply = "erreur : " + e.Message; Close(); }
                }
            });
        }

        public static string LastReply = "";

        // Fermer la connexion efface le statut.
        public static void Stop()
        {
            if (!Available) return;
            Task.Run(() => { lock (gate) Close(); });
        }

        static void Close()
        {
            try { pipe?.Dispose(); } catch { }
            pipe = null;
        }

        static void Send(int op, object payload)
        {
            var body = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(payload));
            var head = new byte[8];
            BitConverter.GetBytes(op).CopyTo(head, 0);
            BitConverter.GetBytes(body.Length).CopyTo(head, 4);
            pipe.Write(head, 0, 8);
            pipe.Write(body, 0, body.Length);
            pipe.Flush();
        }

        static string Read()
        {
            var head = new byte[8];
            if (!Fill(head)) return "";
            var body = new byte[BitConverter.ToInt32(head, 4)];
            return Fill(body) ? Encoding.UTF8.GetString(body) : "";
        }

        static bool Fill(byte[] b)
        {
            var t = Task.Run(() =>
            {
                int n = 0;
                while (n < b.Length) { int r = pipe.Read(b, n, b.Length - n); if (r <= 0) return false; n += r; }
                return true;
            });
            return t.Wait(3000) && t.Result;
        }
    }
}
