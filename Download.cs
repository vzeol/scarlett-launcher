// Telechargement d'un fichier de taille connue, avec une limite d'attente. Commun aux moteurs que Scarlett installe.
using System;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace ScarlettLauncher;

// Name : nom du moteur dans les messages. Wait : temps accorde sans rien recevoir du serveur.
sealed class Download
{
    readonly HttpClient http;
    readonly string name;
    readonly TimeSpan wait;
    readonly CancellationToken cancel;

    public Download(HttpClient http, string name, TimeSpan wait, CancellationToken cancel)
    {
        this.http = http; this.name = name; this.wait = wait; this.cancel = cancel;
    }

    // Ajoute a « to » les « size » octets attendus, jamais plus. progress : octets recus pour ce fichier.
    public async Task Append(string url, Stream to, int size, Action<int> progress)
    {
        using var response = await Connect(url);
        if (!response.IsSuccessStatusCode) throw new IOException($"Le serveur de {name} n’a pas donné le fichier (erreur {(int)response.StatusCode}). Réessaie plus tard.");
        using var stream = await response.Content.ReadAsStreamAsync();
        var buffer = new byte[65536];
        int read, got = 0;
        while ((read = await Read(stream, buffer)) > 0)
        {
            if (got + read > size) throw new InvalidDataException($"Le fichier {name} est trop volumineux.");
            to.Write(buffer, 0, read);
            progress(got += read);
        }
        if (got < size) throw new IOException($"Le téléchargement de {name} s’est arrêté avant la fin. Réessaie.");
    }

    public static string Hex(byte[] hash) => BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();

    public static string Sha256(MemoryStream data)
    {
        data.Position = 0;
        using var sha = SHA256.Create();
        return Hex(sha.ComputeHash(data));
    }

    // Un antivirus lit chaque nouveau programme et le retient quelques secondes.
    public static void WhenFree(Action move)
    {
        for (int left = 20; ; left--)
            try { move(); return; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && left > 0) { Thread.Sleep(500); }
    }

    Exception NoAnswer() => new TimeoutException($"Le serveur de {name} ne répond plus. Vérifie ta connexion, puis réessaie.");

    async Task<HttpResponseMessage> Connect(string url)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(wait);
        try { return await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, limit.Token); }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { throw NoAnswer(); }
        catch (HttpRequestException ex) { throw new IOException($"Impossible de joindre le serveur de {name}. Vérifie ta connexion, puis réessaie.", ex); }
    }

    // Le delai de HttpClient ne couvre pas la lecture du contenu : chaque lecture a le sien.
    async Task<int> Read(Stream stream, byte[] buffer)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var read = stream.ReadAsync(buffer, 0, buffer.Length);
        if (await Task.WhenAny(read, Task.Delay(wait, limit.Token)) == read)
        {
            limit.Cancel();
            return await read;
        }
        _ = read.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted); // lecture abandonnee
        stream.Dispose();
        cancel.ThrowIfCancellationRequested();
        throw NoAnswer();
    }
}
