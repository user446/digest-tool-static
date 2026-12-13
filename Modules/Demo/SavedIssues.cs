using DigestTool.Core;

namespace DigestTool.Demo;

public static class SavedIssues
{
    public static IReadOnlyList<DigestIssue> Read()
    {
        return
        [
            new(new(2026, 12, 6), RunMode.Demo,
            [
                Guide("beginner", 4, "С чего начать на первом острове",
                    "Автор описывает первые бои и объясняет, как выбрать следующую цель на карте.",
                    "Перед боем стоит проверить, какие типы урона действуют на противника."),
                Guide("equipment", 5, "Как сравнивать снаряжение",
                    "В руководстве разобраны типы урона и улучшение оружия с помощью его копий.",
                    "При сравнении двух предметов автор учитывает их уровень и особенности противника.")
            ], 1),
            new(new(2026, 12, 7), RunMode.Demo,
            [
                Guide("boss-tower", 4, "Подготовка к Башне боссов",
                    "Автор предлагает менять снаряжение перед каждым боем и учитывать уязвимости очередного босса.",
                    "Если бой затягивается, автор советует проверить защиту и восстановление здоровья."),
                Guide("items", 5, "Как выбрать предметы для сборки",
                    "Каталог разделён на оружие, шлемы, щиты и аксессуары. В нём можно сравнить свойства предметов.",
                    "Для аксессуаров автор показывает, как меняются способности на разных уровнях.")
            ], 2)
        ];
    }

    private static DigestCard Guide(string slug, int day, string title, string summary, string detail)
    {
        var updated = new DateTimeOffset(2026, 12, day, 0, 0, 0, TimeSpan.Zero);
        var link = new Evidence(slug, SourceKind.Web, $"https://butcherhero-guide.com/guides/{slug}/",
            null, title, "Butcher Hero Guide", null, updated.AddDays(2), ContentBasis.Excerpt, MaterialKind.Guide,
            UpdatedAt: updated);
        return new(slug, title, summary, [link], [new(ClaimKind.Attributed, detail, [slug])], null);
    }
}
