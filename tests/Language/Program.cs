static void Check(bool ok, string why)
{
    if (!ok) throw new Exception(why);
}

var prefs = new Upshift.Core.Services.AppSettings();
foreach (var locale in new[] { "ru-RU", "uk-UA", "be-BY", "en-US", "de-DE" })
{
    var culture = System.Globalization.CultureInfo.GetCultureInfo(locale);
    prefs.Language = "auto";
    Check(prefs.UseRussian(culture) == (locale is "ru-RU" or "uk-UA" or "be-BY"), locale);
    prefs.Language = "en";
    Check(!prefs.UseRussian(culture), "Manual English");
    prefs.Language = "ru";
    Check(prefs.UseRussian(culture), "Manual Russian");
}
Console.WriteLine("Language checks passed");
