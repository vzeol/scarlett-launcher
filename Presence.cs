// Statut Discord (Rich Presence) pendant une partie : parle au client Discord (ou compatible, ex. Serein)
// par son tube local discord-ipc-N. Rien ne sort du PC : c'est le client qui affiche le statut.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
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

        public static string PipeName = "discord-ipc-";
        static NamedPipeClientStream pipe;
        static readonly object gate = new object();

        static string extra, details, state;
        static DateTime since;
        static System.Threading.Timer timer;
        public static string LastReply = "";

        // Affiche le statut, mis a jour toutes les 15 s avec ce que la partie montre (Live) : ligne 1 = mission
        // et situation (« <titre de la mission> · Au volant »), ligne 2 = % de completion + extraLine (ex. « 42 h de jeu »).
        // Sans effet si aucun client Discord n'ecoute.
        public static void Start(string extraLine, DateTime start)
        {
            if (!Available) return;
            Task.Run(() =>
            {
                lock (gate)
                {
                    Close();
                    extra = extraLine; since = start; Compose(out details, out state);
                    ticks = 0; silent = 0;
                    Connect();
                    timer = new System.Threading.Timer(_ => Refresh(), null, 5000, 5000);
                }
            });
        }

        static void Connect()
        {
            try
            {
                // Liste des tubes ouverts, pour ne pas attendre sur ceux qui n'existent pas (null : liste illisible, on essaie tout).
                HashSet<string> open = null;
                try { open = new HashSet<string>(Directory.GetFiles(@"\\.\pipe\").Select(f => f.Substring(f.LastIndexOf('\\') + 1)), StringComparer.OrdinalIgnoreCase); } catch { }
                for (int i = 0; i < 10 && pipe == null; i++)
                {
                    if (open != null && !open.Contains(PipeName + i)) continue;
                    var p = new NamedPipeClientStream(".", PipeName + i, PipeDirection.InOut, PipeOptions.Asynchronous);
                    try { p.Connect(300); pipe = p; } catch { p.Dispose(); }
                }
                if (pipe == null) { LastReply = "Discord pas trouve"; return; }
                Send(0, new Dictionary<string, object> { ["v"] = 1, ["client_id"] = ClientId });
                LastReply = Read();
                // Discord en train de demarrer : il accepte la connexion sans repondre. On coupe et on reessaie.
                if (!LastReply.Contains("READY")) { LastReply = "pas de reponse : " + LastReply; ClosePipe(); return; }
                SendActivity();
            }
            catch (Exception e) { LastReply = "erreur : " + e.Message; ClosePipe(); }
        }

        // Toutes les 5 s tant que Discord n'est pas joint : nouvel essai (Discord ouvert ou relance pendant la partie).
        // Ensuite toutes les 15 s : si la situation en jeu a change (pause, vehicule, arme), on met le statut a jour ;
        // et chaque minute on le renvoie, pour voir si Discord a ete coupe ou l'a perdu.
        static int ticks, silent;
        static void Refresh()
        {
            if (!System.Threading.Monitor.TryEnter(gate)) return; // le passage precedent n'a pas fini
            try
            {
                if (timer == null) return; // partie finie
                ticks++;
                bool linked = pipe != null && pipe.IsConnected;
                if (linked && ticks % 3 != 0) return;
                Compose(out var d, out var st);
                bool changed = d != details || st != state;
                details = d; state = st;
                if (!linked) { ClosePipe(); Connect(); }
                else if (changed || ticks % 12 == 0) try { SendActivity(); } catch { ClosePipe(); }
            }
            catch { }
            finally { System.Threading.Monitor.Exit(gate); }
        }

        static void Compose(out string d, out string st)
        {
            var mission = Live.Mission();
            var where = Live.Describe();
            d = string.Join(" · ", new[] { mission, where }.Where(x => !string.IsNullOrEmpty(x)));
            if (d == "") d = "En jeu";
            var pct = Live.Completion();
            st = string.Join(" · ", new[] { pct > 0 ? pct.ToString("0.#", System.Globalization.CultureInfo.GetCultureInfo("fr-FR")) + " %" : null, extra }.Where(x => !string.IsNullOrEmpty(x)));
        }

        static void SendActivity()
        {
            var activity = new Dictionary<string, object>
            {
                ["details"] = details,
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
            if (silent >= 3) return; // client qui n'accuse jamais reception : on lui parle sans attendre de reponse
            LastReply = Read();
            if (LastReply == "") { silent++; ClosePipe(); } // coupe ou muet : on se reconnecte au prochain passage
            else silent = 0;
        }

        // Fermer la connexion efface le statut.
        public static void Stop()
        {
            if (!Available) return;
            Task.Run(() => { lock (gate) Close(); Live.Detach(); });
        }

        static void Close()
        {
            try { timer?.Dispose(); } catch { }
            timer = null;
            ClosePipe();
        }

        static void ClosePipe()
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
