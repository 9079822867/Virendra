using System;
using System.IO;
using System.Linq;
using System.Web;
using System.Web.Hosting;

namespace VIRENDRA.Infrastructure
{
    /// <summary>
    /// Saves uploaded files after checking size, extension and the file's real signature (magic bytes).
    /// Public images (notification banners) go under ~/Uploads; private documents under ~/App_Data.
    /// </summary>
    public static class FileStore
    {
        public const int MaxBytes = 2 * 1024 * 1024;   // 2 MB

        public static readonly string[] ImageExtensions = { ".jpg", ".jpeg", ".png", ".webp", ".gif" };
        public static readonly string[] DocumentExtensions = { ".pdf", ".jpg", ".jpeg", ".png", ".webp" };
        /// <summary>Photos only (no PDF): every document upload except GST.</summary>
        public static readonly string[] PhotoExtensions = { ".jpg", ".jpeg", ".png", ".webp" };

        /// <summary>
        /// Saves to virtualFolder (e.g. "~/Uploads/Notifications") under a random name.
        /// Returns the saved file name, or null with error set.
        /// </summary>
        public static string Save(HttpPostedFileBase file, string virtualFolder, string[] allowed, out string error)
        {
            error = null;
            if (file == null || file.ContentLength == 0) { error = "Choose a file."; return null; }
            if (file.ContentLength > MaxBytes) { error = "File must be 2 MB or smaller."; return null; }

            string ext = Path.GetExtension(file.FileName ?? "").ToLowerInvariant();
            if (!allowed.Contains(ext)) { error = "Allowed file types: " + string.Join(", ", allowed); return null; }

            byte[] data;
            using (var ms = new MemoryStream())
            {
                file.InputStream.CopyTo(ms);
                data = ms.ToArray();
            }
            if (!HasValidSignature(data, ext)) { error = "The file content does not match its type."; return null; }

            string dir = HostingEnvironment.MapPath(virtualFolder);
            string name = Guid.NewGuid().ToString("N") + (ext == ".jpeg" ? ".jpg" : ext);
            try
            {
                Directory.CreateDirectory(dir);
                File.WriteAllBytes(Path.Combine(dir, name), data);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException)
            {
                // Seen on the live server: the IIS app pool user could not write to ~/Uploads.
                ErrorLogger.Log(ex, ErrorLogger.Code, "FileStore/Save " + virtualFolder);
                error = "The server could not save the file (no write permission on the " + virtualFolder.TrimStart('~') +
                        " folder). Ask the server admin to give the IIS app pool Modify rights on the Uploads folder.";
                return null;
            }
            return name;
        }

        /// <summary>Full disk path of a stored file name, or null when the name is unsafe / missing.</summary>
        public static string PathOf(string virtualFolder, string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName) || fileName.IndexOfAny(new[] { '/', '\\', ':' }) >= 0 || fileName.Contains(".."))
                return null;
            string path = Path.Combine(HostingEnvironment.MapPath(virtualFolder), fileName);
            return File.Exists(path) ? path : null;
        }

        public static void TryDelete(string virtualFolder, string fileName)
        {
            try
            {
                string path = PathOf(virtualFolder, fileName);
                if (path != null) File.Delete(path);
            }
            catch { /* a stale file is harmless */ }
        }

        public static string MimeType(string fileName)
        {
            switch (Path.GetExtension(fileName ?? "").ToLowerInvariant())
            {
                case ".pdf":  return "application/pdf";
                case ".png":  return "image/png";
                case ".gif":  return "image/gif";
                case ".webp": return "image/webp";
                default:      return "image/jpeg";
            }
        }

        private static bool HasValidSignature(byte[] d, string ext)
        {
            bool Starts(params byte[] sig) => d.Length >= sig.Length && !sig.Where((b, i) => d[i] != b).Any();
            switch (ext)
            {
                case ".jpg":
                case ".jpeg": return Starts(0xFF, 0xD8, 0xFF);
                case ".png":  return Starts(0x89, 0x50, 0x4E, 0x47);
                case ".gif":  return Starts(0x47, 0x49, 0x46, 0x38);
                case ".pdf":  return Starts(0x25, 0x50, 0x44, 0x46);
                case ".webp": return d.Length >= 12 && Starts(0x52, 0x49, 0x46, 0x46)
                                     && d[8] == 0x57 && d[9] == 0x45 && d[10] == 0x42 && d[11] == 0x50;
                default:      return false;
            }
        }
    }
}
