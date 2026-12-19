using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;

namespace Emutastic
{
    /// <summary>
    /// `Emutastic --selftest-recording [--portable]`: the recorder driven the way a game drives it, in real time: a game
    /// drawing 30 pictures a second into a 60 fps recording, with sound, for 4 seconds; once at 1080p (encoded live)
    /// and once at 320x240 (raw, encoded after). Each result must play at the speed it was recorded (as long as the
    /// recording, 60 frames a second), carry its sound for as long, and an HD picture must not be upscaled.
    /// Needs ffmpeg and ffprobe. Exit 0 = all pass.
    /// </summary>
    internal static class RecordingSelfTest
    {
        private static int _failed;

        private static void Check(string what, bool ok, string? detail = null)
        {
            Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {what}{(detail != null ? $"  ({detail})" : "")}");
            if (!ok) _failed++;
        }

        public static int Run()
        {
            Check("a 4K picture records at 1080p", Services.RecordingService.InputSize(3840, 2160) == (1920, 1080));
            Check("a 720p picture records as it is", Services.RecordingService.InputSize(1280, 720) == (1280, 720));
            Check("a small picture records as it is", Services.RecordingService.InputSize(320, 240) == (320, 240));

            string dir = Path.Combine(Path.GetTempPath(), $"emutastic-rec-selftest-{Environment.ProcessId}");
            Directory.CreateDirectory(dir);
            try
            {
                Record(dir, "hd", 1920, 1080, expectW: 1920, expectH: 1080);
                Record(dir, "small", 320, 240, expectW: 640, expectH: 480);
                Record(dir, "every frame", 320, 240, expectW: 640, expectH: 480, picturesPerSecond: 60.0988);
                Record(dir, "gpu read-back", 1920, 1080, expectW: 1920, expectH: 1080, gpuPath: true);
            }
            finally { try { Directory.Delete(dir, recursive: true); } catch { } }
            Console.WriteLine(_failed == 0 ? "=== PASS ===" : $"=== FAIL: {_failed} failed ===");
            return _failed == 0 ? 0 : 1;
        }

        private static void Record(string dir, string name, int w, int h, int expectW, int expectH,
                                   double picturesPerSecond = 30.0, bool gpuPath = false)
        {
            const double seconds = 4.0;
            string output = Path.Combine(dir, name + ".mp4");
            var settings = new Services.RecordingEncodeSettings { Quality = "Medium", OutputScale = 2, Encoder = "Auto" };
            var rec = new Services.RecordingService();
            string? done = "pending";
            // The GPU path: RGBA rows from unmanaged memory, each handed over two frames after it was shown with the
            // time it was shown (as the read-back ring delivers them).
            string? err = rec.Start(output, w, h, 60.0, 48000, e => done = e, settings, gpuPath ? "rgba" : "bgra");
            IntPtr native = gpuPath ? System.Runtime.InteropServices.Marshal.AllocHGlobal(w * h * 4) : IntPtr.Zero;
            var shownAt = new System.Collections.Generic.Queue<(int Picture, long Ticks)>();
            Check($"{name}: recording starts", err == null, err);
            if (err != null) return;

            var frame = new byte[w * h * 4];
            var sound = new byte[480 * 4];   // 10 ms of 48 kHz stereo S16LE
            var clock = Stopwatch.StartNew();
            long nextPicture = 0, nextSound = 0;
            int pictures = 0;
            while (clock.Elapsed.TotalSeconds < seconds)
            {
                double ms = clock.Elapsed.TotalMilliseconds;
                if (ms >= nextPicture * 1000.0 / picturesPerSecond)
                {
                    if (gpuPath)
                    {
                        shownAt.Enqueue((pictures, rec.NowTicks));
                        if (shownAt.Count > 2)
                        {
                            var (_, ticks) = shownAt.Dequeue();
                            // Pure red in RGBA byte order.
                            for (int i = 0; i < frame.Length; i += 4) { frame[i] = 255; frame[i + 1] = 0; frame[i + 2] = 0; frame[i + 3] = 255; }
                            System.Runtime.InteropServices.Marshal.Copy(frame, 0, native, frame.Length);
                            rec.QueueVideoFrame(native, frame.Length, ticks);
                        }
                    }
                    else
                    {
                        Array.Fill(frame, (byte)(pictures * 7));
                        rec.QueueVideoFrame(frame, frame.Length);
                    }
                    pictures++;
                    nextPicture++;
                }
                if (ms >= nextSound * 10.0)
                {
                    for (int i = 0; i < 480; i++)
                    {
                        short v = (short)(Math.Sin((nextSound * 480 + i) * 2 * Math.PI * 440 / 48000) * 8000);
                        sound[i * 4] = sound[i * 4 + 2] = (byte)v;
                        sound[i * 4 + 1] = sound[i * 4 + 3] = (byte)(v >> 8);
                    }
                    rec.QueueAudioSamples(sound, sound.Length);
                    nextSound++;
                }
                Thread.Sleep(1);
            }
            rec.Stop();
            rec.EncodeTask?.Wait(TimeSpan.FromMinutes(2));
            if (native != IntPtr.Zero) System.Runtime.InteropServices.Marshal.FreeHGlobal(native);
            Check($"{name}: saved", done == null && File.Exists(output), done);
            if (!File.Exists(output)) return;

            string? Probe(string entries, string stream)
            {
                var psi = new ProcessStartInfo("ffprobe", $"-v error -select_streams {stream} -count_frames " +
                                               $"-show_entries {entries} -of default=noprint_wrappers=1:nokey=1 \"{output}\"")
                { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
                using var p = Process.Start(psi)!;
                string text = p.StandardOutput.ReadToEnd().Trim();
                p.WaitForExit(30_000);
                return text;
            }
            string[] video = (Probe("stream=width,height,r_frame_rate,nb_read_frames", "v:0") ?? "").Split('\n');
            double audioSeconds = double.TryParse(Probe("stream=duration", "a:0"), NumberStyles.Float,
                                                  CultureInfo.InvariantCulture, out double a) ? a : -1;
            int vw = video.Length > 0 && int.TryParse(video[0], out int x) ? x : -1;
            int vh = video.Length > 1 && int.TryParse(video[1], out int y) ? y : -1;
            string rate = video.Length > 2 ? video[2].Trim() : "";
            int frames = video.Length > 3 && int.TryParse(video[3], out int f) ? f : -1;
            Check($"{name}: size {expectW}x{expectH}", vw == expectW && vh == expectH, $"{vw}x{vh}");
            Check($"{name}: 60 frames a second", rate == "60/1", rate);
            Check($"{name}: as long as the recording (about {seconds * 60:F0} frames)", Math.Abs(frames - seconds * 60) <= 8,
                  $"{frames} frames from {pictures} pictures");
            Check($"{name}: sound as long as the recording", Math.Abs(audioSeconds - seconds) <= 0.2, $"{audioSeconds:F2} s");
            if (gpuPath)
            {
                // One frame from the middle as raw RGB: red must stay red.
                var psi = new ProcessStartInfo("ffmpeg", $"-v error -ss 2 -i \"{output}\" -frames:v 1 -vf scale=8:8 -f rawvideo -pix_fmt rgb24 -")
                { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
                using var p = Process.Start(psi)!;
                using var ms = new MemoryStream();
                p.StandardOutput.BaseStream.CopyTo(ms);
                p.WaitForExit(30_000);
                byte[] px = ms.ToArray();
                bool red = px.Length >= 3 && px[0] > 200 && px[1] < 60 && px[2] < 60;
                Check($"{name}: RGBA frames keep their colors", red, px.Length >= 3 ? $"rgb {px[0]},{px[1]},{px[2]}" : "no frame");
            }
            if (picturesPerSecond > 59)
                Check($"{name}: a game drawing every frame records without repeats", rec.FramesRepeated <= 2,
                      $"{rec.FramesRepeated} repeated");
        }
    }
}
