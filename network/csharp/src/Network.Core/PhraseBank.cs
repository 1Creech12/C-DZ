namespace Network.Core;

public static class PhraseBank
{
    private static readonly string[] Phrases =
    {
        "Привет! Рад тебя видеть.",
        "Интересно, расскажи подробнее.",
        "А что ты об этом думаешь?",
        "Согласен, звучит логично.",
        "Хорошая мысль!",
        "Давай обсудим это ещё раз.",
        "Неожиданно, но любопытно.",
        "Я всё записал в журнал.",
        "Продолжай, я слушаю.",
        "Пожалуй, ты прав."
    };

    public static string Next() => Phrases[Random.Shared.Next(Phrases.Length)];
}
