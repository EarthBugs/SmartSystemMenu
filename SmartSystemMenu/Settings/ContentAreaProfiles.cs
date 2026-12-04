using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Xml.Linq;
using SmartSystemMenu.Native.Structs;
using SmartSystemMenu.Utils;

namespace SmartSystemMenu.Settings
{
    enum FullscreenExitKey
    {
        Escape,
        F11,
        AltEnter
    }

    sealed class ContentAreaProfile
    {
        public const int DefaultDpi = 96;
        public const int MaximumOffset = 65535;

        public Rect Offsets { get; }
        public int Dpi { get; }
        public FullscreenExitKey ExitKey { get; }

        public ContentAreaProfile(Rect offsets, int dpi, FullscreenExitKey exitKey)
        {
            Offsets = offsets;
            Dpi = dpi;
            ExitKey = exitKey;
        }

        public Rect OffsetsAtDpi(int dpi)
        {
            int Scale(int offset) => (int)Math.Round(offset * (double)dpi / Dpi, MidpointRounding.AwayFromZero);
            return new Rect { Left = Scale(Offsets.Left), Top = Scale(Offsets.Top), Right = Scale(Offsets.Right), Bottom = Scale(Offsets.Bottom) };
        }
    }

    sealed class ContentAreaProfiles
    {
        private readonly string _fileName;
        private readonly string _mutexName;

        public ContentAreaProfiles(string fileName)
        {
            _fileName = fileName;
            using var hash = SHA256.Create();
            var name = hash.ComputeHash(Encoding.UTF8.GetBytes(Path.GetFullPath(fileName).ToUpperInvariant()));
            _mutexName = @"Local\SmartSystemMenu.ContentAreas." + BitConverter.ToString(name).Replace("-", "");
        }

        public ContentAreaProfile Find(string executable)
        {
            var item = FindProgram(ReadDocument(), executable);
            if (item == null ||
                !TryReadOffset(item, "left", out var left) || !TryReadOffset(item, "top", out var top) ||
                !TryReadOffset(item, "right", out var right) || !TryReadOffset(item, "bottom", out var bottom) ||
                !int.TryParse((string)item.Attribute("dpi"), out var dpi) || dpi <= 0 ||
                !Enum.TryParse((string)item.Attribute("exitKey"), out FullscreenExitKey exitKey) ||
                !Enum.IsDefined(typeof(FullscreenExitKey), exitKey))
            {
                return null;
            }
            return new ContentAreaProfile(new Rect { Left = left, Top = top, Right = right, Bottom = bottom }, dpi, exitKey);
        }

        public void Save(string executable, ContentAreaProfile profile)
        {
            using var mutex = new Mutex(false, _mutexName);
            try
            {
                if (!mutex.WaitOne(TimeSpan.FromSeconds(2)))
                {
                    throw new IOException("Content area settings are in use by another process.");
                }
            }
            catch (AbandonedMutexException)
            {
                // The previous writer ended. The committed settings file is still usable.
            }

            try
            {
                var document = ReadDocument();
                FindProgram(document, executable)?.Remove();
                if (profile != null)
                {
                    var offsets = profile.Offsets;
                    document.Root.Add(new XElement("program",
                        new XAttribute("executable", executable), new XAttribute("dpi", profile.Dpi),
                        new XAttribute("left", offsets.Left), new XAttribute("top", offsets.Top),
                        new XAttribute("right", offsets.Right), new XAttribute("bottom", offsets.Bottom),
                        new XAttribute("exitKey", profile.ExitKey)));
                }

                var temporary = _fileName + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    FileUtils.Save(temporary, document);
                    if (File.Exists(_fileName))
                    {
                        File.Replace(temporary, _fileName, null);
                    }
                    else
                    {
                        File.Move(temporary, _fileName);
                    }
                }
                finally
                {
                    File.Delete(temporary);
                }
            }
            finally
            {
                mutex.ReleaseMutex();
            }
        }

        private XDocument ReadDocument()
        {
            if (!File.Exists(_fileName))
            {
                return new XDocument(new XElement("contentAreas"));
            }
            using var stream = File.Open(_fileName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return XDocument.Load(stream);
        }

        private static XElement FindProgram(XDocument document, string executable) =>
            document.Root.Elements("program").FirstOrDefault(x =>
                string.Equals((string)x.Attribute("executable"), executable, StringComparison.OrdinalIgnoreCase));

        private static bool TryReadOffset(XElement item, string name, out int value) =>
            int.TryParse((string)item.Attribute(name), out value) && value >= 0 && value <= ContentAreaProfile.MaximumOffset;
    }
}
