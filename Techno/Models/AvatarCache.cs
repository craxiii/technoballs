using System.Collections.Concurrent;
using System.Windows.Media.Imaging;

namespace Techno.Models
{
    public static class AvatarCache
    {
        private static readonly ConcurrentDictionary<string, BitmapImage> _cache = new ConcurrentDictionary<string, BitmapImage>();

        public static BitmapImage? Get(string username)
        {
            if (string.IsNullOrEmpty(username)) return null;
            return _cache.TryGetValue(username.ToLowerInvariant(), out var bitmap) ? bitmap : null;
        }

        public static void Set(string username, BitmapImage bitmap)
        {
            if (string.IsNullOrEmpty(username) || bitmap == null) return;
            if (!bitmap.IsFrozen) bitmap.Freeze();
            _cache[username.ToLowerInvariant()] = bitmap;
        }
    }
}