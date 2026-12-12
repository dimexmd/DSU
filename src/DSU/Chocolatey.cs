using System.Net.Http.Headers;
using System.Xml.Linq;

namespace DSU;

/// <summary>What the Chocolatey catalog knows about a program winget doesn't know.</summary>
public sealed class WebInfo
{
    /// <summary>Newest version, or "" when the catalog has no such program.</summary>
    public string Version { get; set; } = "";
    public string Url { get; set; } = "";
    /// <summary>Package id in the catalog ("" for answers from the user's own sources).</summary>
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public DateTime Checked { get; set; }
}

/// <summary>
/// The open Chocolatey catalog used only as a version reference (like SUMo's database):
/// DSU asks "what is the newest version of X" and links to the program's site. Nothing is installed through it.
/// </summary>
public static class Chocolatey
{
    /// <summary>Shown in the "Источник" column for answers from the web catalog (not the choco program).</summary>
    public const string WebSource = "Chocolatey.org";

    static readonly HttpClient Http = MakeClient();

    static HttpClient MakeClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        c.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("DSU", SelfUpdate.Current.ToString()));
        return c;
    }

    static readonly XNamespace A = "http://www.w3.org/2005/Atom";
    static readonly XNamespace D = "http://schemas.microsoft.com/ado/2007/08/dataservices";
    static readonly XNamespace M = "http://schemas.microsoft.com/ado/2007/08/dataservices/metadata";

    public static async Task<WebInfo> LookupAsync(string programName, CancellationToken ct = default)
    {
        var q = Classifier.SearchName(programName);
        var url = "https://community.chocolatey.org/api/v2/Search()?searchTerm='" +
                  Uri.EscapeDataString(q.Replace("'", "''")) +
                  "'&targetFramework=''&includePrerelease=false&$filter=IsLatestVersion&$top=10";
        var doc = XDocument.Parse(await Http.GetStringAsync(url, ct));
        foreach (var e in doc.Root?.Elements(A + "entry") ?? Enumerable.Empty<XElement>())
        {
            var id = e.Element(A + "title")?.Value ?? "";
            var p = e.Element(M + "properties");
            if (p == null) continue;
            var title = p.Element(D + "Title")?.Value ?? id;
            if (!Same(title, q) && !Same(id, q)) continue;
            var proj = p.Element(D + "ProjectUrl")?.Value;
            return new WebInfo
            {
                Version = p.Element(D + "Version")?.Value ?? "",
                Title = title,
                Id = id,
                Url = string.IsNullOrWhiteSpace(proj) ? $"https://community.chocolatey.org/packages/{id}" : proj!,
                Checked = DateTime.Now,
            };
        }
        return new WebInfo { Checked = DateTime.Now };
    }

    /// <summary>Strict: same name apart from case, spaces and "install"/"portable" suffixes.</summary>
    static bool Same(string candidate, string query)
    {
        var x = Scanner.Norm(candidate);
        var y = Scanner.Norm(query);
        if (y.Length < 3) return false;
        foreach (var suffix in new[] { "", "install", "portable", "app" })
            if (x == y + suffix) return true;
        return false;
    }
}
