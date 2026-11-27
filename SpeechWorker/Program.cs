using System;
using System.Linq;
using System.Speech.Recognition;
using System.Text;
using System.Threading;

internal static class Program
{
    private static string Packet(string kind, string text)
    {
        return kind + "\t" + Convert.ToBase64String(Encoding.UTF8.GetBytes(text));
    }

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            var recognizers = SpeechRecognitionEngine.InstalledRecognizers();
            if (args.Length > 0 && args[0] == "--probe")
            {
                Console.WriteLine(Packet("Languages", string.Join(", ", recognizers.Select(item => item.Culture.Name))));
                return recognizers.Count > 0 ? 0 : 2;
            }
            var requested = args.Length > 0 ? args[0] : "en-US";
            var recognizer = recognizers.FirstOrDefault(item => item.Culture.Name.Equals(requested, StringComparison.OrdinalIgnoreCase))
                ?? recognizers.FirstOrDefault(item => item.Culture.TwoLetterISOLanguageName == requested.Split('-')[0])
                ?? recognizers.FirstOrDefault();
            if (recognizer == null) throw new InvalidOperationException("Install a desktop speech language in Windows Settings to use voice tracking.");

            using (var recognition = new SpeechRecognitionEngine(recognizer))
            using (var finished = new ManualResetEvent(false))
            {
                recognition.LoadGrammar(new DictationGrammar());
                recognition.SpeechHypothesized += (sender, e) => Console.WriteLine(Packet("Partial", e.Result.Text));
                recognition.SpeechRecognized += (sender, e) =>
                {
                    if (e.Result.Confidence >= 0.25f) Console.WriteLine(Packet("Final", e.Result.Text));
                    else Console.WriteLine(Packet("Reset", ""));
                };
                recognition.SpeechRecognitionRejected += (sender, e) => Console.WriteLine(Packet("Reset", ""));
                recognition.RecognizeCompleted += (sender, e) =>
                {
                    if (e.Error != null) Console.WriteLine(Packet("Error", e.Error.Message));
                    finished.Set();
                };
                recognition.SetInputToDefaultAudioDevice();
                recognition.RecognizeAsync(RecognizeMode.Multiple);
                Console.WriteLine(Packet("Ready", recognizer.Culture.Name));
                finished.WaitOne();
            }
            return 0;
        }
        catch (Exception error)
        {
            Console.WriteLine(Packet("Error", error.Message));
            return 1;
        }
    }
}
