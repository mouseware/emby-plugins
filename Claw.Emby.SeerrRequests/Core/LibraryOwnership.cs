using Claw.Emby.Shared;

namespace Claw.Emby.SeerrRequests.Core
{
    /// <summary>Shared ownership copy for Seerr menu labels and trailer-to-library lookup input.</summary>
    public static class LibraryOwnership
    {
        public const string InLibraryMessage = "This title is already in your library.";
        public const string MenuName = "In your library";

        public static string PlayName(string type)
        {
            return string.Equals(type, "Series", System.StringComparison.OrdinalIgnoreCase)
                ? "Play series"
                : "Play movie";
        }

        public static TrailerInfo FromItem(RequestItem item)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.Id)) return null;
            var extra = !string.IsNullOrWhiteSpace(item.ExtraType) && string.IsNullOrWhiteSpace(item.ChannelId);
            return new TrailerInfo
            {
                Id = item.Id,
                Name = item.Name,
                Year = item.Year,
                Imdb = item.Imdb,
                Tmdb = item.Tmdb,
                IsLibraryExtra = extra
            };
        }
    }
}
