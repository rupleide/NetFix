using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Controls.Primitives;
using System.Windows.Shell;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Cursors = System.Windows.Input.Cursors;
using FontFamily = System.Windows.Media.FontFamily;
using Button = System.Windows.Controls.Button;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Orientation = System.Windows.Controls.Orientation;
using Path = System.Windows.Shapes.Path;

namespace NetFix;

public partial class MainWindow
{
    private enum FaqAction { None, OpenServices, OpenSettings, OpenLog, OpenHostsMods, OpenYoutubeWs, OpenDns }

    private sealed record FaqQuestion(string Question, string[] Steps, string? ActionText = null, FaqAction Action = FaqAction.None);

    private sealed record FaqSection(string Title, string IconKey, string[] Keywords, FaqQuestion[] Questions);

    private enum FaqView { Home, Section, Search, Mobile }

    private FaqView _faqView = FaqView.Home;
    private FaqSection? _faqSection;

    private static readonly FaqSection[] FaqSections =
    [
        new("Telegram", "TelegramLogoIcon", ["телеграм", "телега", "тг", "tg", "tgwsproxy", "прокси"],
        [
            new("Telegram не грузит, хотя TgWsProxy включён",
            [
                "Проверьте, что прокси включён в самом Telegram: Настройки → Продвинутые настройки → Тип соединения. Должен быть выбран прокси 127.0.0.1.",
                "Если прокси там нет, выключите и снова включите TgWsProxy в «Сервисах». Telegram предложит подключить прокси, нажмите «Подключить».",
                "Не помогло - перезапустите Telegram полностью, через значок в трее → «Выход»."
            ], "Открыть Сервисы", FaqAction.OpenServices),
            new("Текст грузится, а фото, видео и кружочки - нет",
            [
                "Тяжёлые файлы через прокси идут медленнее, иногда нужно подождать.",
                "Перезапустите TgWsProxy в «Сервисах».",
                "Если не помогло, смените стратегию Zapret: часть медиа Telegram отдаёт через сервера, которые обходит именно Zapret."
            ], "Открыть Сервисы", FaqAction.OpenServices),
            new("Пропал значок TgWsProxy возле часов",
            [
                "TgWsProxy управляется из NetFix: откройте «Сервисы» и включите TgWsProxy переключателем.",
                "Значок мог спрятаться в скрытые значки трея, нажмите стрелку «^» возле часов."
            ], "Открыть Сервисы", FaqAction.OpenServices),
            new("Нужен ли Zapret, если пользуюсь только Telegram?",
            [
                "Нет. Для Telegram достаточно TgWsProxy.",
                "Zapret нужен для Discord, YouTube и других заблокированных сайтов. Лишнее можно отключить в настройках, раздел «Компоненты»."
            ], "Открыть настройки", FaqAction.OpenSettings),
            new("Ссылки t.me не открываются в браузере",
            [
                "В Zapret 2 NetFix сам добавляет t.me и telegram.me в список обхода. Перезапустите Zapret, если он был включён до обновления NetFix.",
                "В Zapret 1 так не работает: скопируйте ссылку и вставьте её в поиск Telegram Desktop, она откроется там. Или перейдите на Zapret 2 в настройках, раздел «Zapret»."
            ], "Открыть настройки", FaqAction.OpenSettings),
            new("Прокси включён, но Telegram всё равно не подключается",
            [
                "Откройте настройки NetFix и включите «Выключить TLS для CF-прокси в TgWsProxy». NetFix сам поменяет настройку TgWsProxy и перезапустит прокси.",
                "После этого перезапустите Telegram.",
                "Не помогло - выключите эту настройку обратно и смените стратегию Zapret: часть подключений Telegram идёт через Cloudflare."
            ], "Открыть настройки", FaqAction.OpenSettings),
            new("Telegram медленно подключается после включения компьютера",
            [
                "TgWsProxy запускается вместе с NetFix. Если NetFix не стартует с Windows, прокси появится только после его открытия.",
                "Включите в настройках «Запускать NetFix вместе с Windows» и «Запускать TgWsProxy вместе с Windows»."
            ], "Открыть настройки", FaqAction.OpenSettings)
        ]),
        new("Discord", "DiscordLogoIcon", ["дискорд", "дс", "ds", "голос", "войс", "звонок"],
        [
            new("Бесконечная «Проверка обновлений» при запуске",
            [
                "Смените стратегию Zapret в «Сервисах» и перезапустите Discord.",
                "Выключите другие VPN и прокси, они конфликтуют с Zapret.",
                "Не помогло - переустановите Discord с официального сайта, при включённом Zapret."
            ], "Открыть Сервисы", FaqAction.OpenServices),
            new("Не подключается к голосовому каналу или нет звука",
            [
                "Голос Discord идёт по UDP. Откройте «Сервисы» → «Дополнительно» и в «Игровом фильтре» выберите «UDP» или «TCP и UDP».",
                "После изменения перезапустите Zapret, NetFix предложит это сам."
            ], "Открыть Сервисы", FaqAction.OpenServices),
            new("Не видно демонстрацию экрана",
            [
                "Смените регион голосового канала в его настройках на любой другой, например Rotterdam или Madrid.",
                "Настройки Discord → Голос и видео → выключите «Аппаратное ускорение H.264».",
                "После смены стратегии полностью перезапустите Discord."
            ]),
            new("Discord не устанавливается",
            [
                "Установщик Discord сам скачивает файлы и без обхода блокировок падает.",
                "Сначала включите Zapret в NetFix, потом запускайте установщик."
            ], "Открыть Сервисы", FaqAction.OpenServices)
        ]),
        new("YouTube и сайты", "LucideMonitorPlay", ["ютуб", "ютюб", "youtube", "сайт", "браузер", "видео", "превью", "обложки", "картинки"],
        [
            new("YouTube не работает, хотя Zapret включён",
            [
                "В Zapret 2 сначала попробуйте режим YouTube WS: «Сервисы» → «Дополнительно» → «Загрузка видео YouTube». Переключайте варианты по очереди: Disorder, Fake, Disorder 2. После каждого перезапустите Zapret и обновите вкладку с видео.",
                "Не помогло - загляните в другие опции там же: «Игровой фильтр» и «Обход по IP-адресам» иногда тоже влияют на YouTube.",
                "Если всё равно не грузит, провайдер мог поменять блокировку. Откройте «Сервисы» → «Проверить все стратегии»: NetFix проверит все варианты и запомнит рабочие, это займёт около 10 минут.",
                "Или выберите другую стратегию вручную в строке «Стратегия»."
            ], "Открыть настройку YouTube", FaqAction.OpenYoutubeWs),
            new("На YouTube нет превью (картинок к видео)",
            [
                "Включите hosts-мод «YouTube превью»: «Моды» → «Hosts-файлы». NetFix сам подберёт рабочий адрес для картинок.",
                "Или включите сразу все рекомендуемые моды: «Моды» → «Помощь» → «Добавить рекомендуемые моды». Там же превью, Instagram, X и нейросети.",
                "После включения полностью перезапустите браузер, он держит старые адреса в памяти.",
                "Не помогло - выключите в браузере «Безопасный DNS» (DNS over HTTPS): с ним браузер не смотрит в файл hosts."
            ], "Открыть hosts-моды", FaqAction.OpenHostsMods),
            new("Некоторые сайты перестали открываться после включения Zapret",
            [
                "Стратегия может конфликтовать с защитой конкретного сайта, так бывает со Steam, банками, некоторыми сервисами.",
                "Смените стратегию в «Сервисах», например на вариант с ALT в названии.",
                "Если нужен только этот сайт, на время выключите Zapret."
            ], "Открыть Сервисы", FaqAction.OpenServices),
            new("Включил hosts-мод, а сайт всё равно не открывается",
            [
                "Полностью перезапустите браузер, он держит старые адреса в памяти.",
                "Выключите в браузере «Безопасный DNS» (DNS over HTTPS): с ним браузер не смотрит в файл hosts.",
                "Не используйте одновременно DNS и hosts от одного проекта, например GeoHide. Они мешают друг другу."
            ]),
            new("Как добавить свой сайт в обход",
            [
                "Откройте «Моды» → «Списки доменов» и добавьте домен сайта.",
                "Или впишите домен в файл C:\\Zapret\\lists\\list-general-user.txt и перезапустите Zapret. Для Zapret 2 папка другая: C:\\Zapret\\v2\\lists.",
                "Если сайт так и не заработал, загляните в list-exclude.txt в той же папке. Домены оттуда Zapret пропускает, например twitch.tv. Удалите строку с доменом и перезапустите Zapret."
            ]),
            new("Как изменить стратегию под себя",
            [
                "Не правьте файлы general….bat в C:\\Zapret: обновление Zapret их перезапишет.",
                "Скопируйте подходящий .bat, измените копию и добавьте её как мод-стратегию в разделе «Моды».",
                "Домены удобнее добавлять не в сам .bat, а в список C:\\Zapret\\lists\\list-general-user.txt. После изменения перезапустите Zapret. Для Zapret 2 список лежит в C:\\Zapret\\v2\\lists."
            ]),
            new("Как разблокировать нейросети: ChatGPT, Gemini, Claude",
            [
                "Нейросети чаще всего закрыты не провайдером, а самим сервисом для России, поэтому Zapret тут не помогает.",
                "Проще всего сменить DNS: «Сервисы» → «DNS» и выберите сервер с пометкой «для ИИ», например GeoHide или WLRus. В большинстве случаев этого хватает. Если после смены сайты не откроются, NetFix сам вернёт прежний DNS.",
                "Не помог один сервер - попробуйте другой «для ИИ» из того же списка.",
                "Второй способ - «Моды» → «Hosts-файлы»: включите авто-мод dns.malw.link или GeoHide. В них уже есть ChatGPT, Gemini, AI Studio, Claude, Spotify и другие сервисы.",
                "Не включайте DNS и hosts от одного проекта, например GeoHide, одновременно, и не включайте оба hosts-мода сразу: они мешают друг другу.",
                "После любой смены полностью перезапустите браузер и выключите в нём «Безопасный DNS», иначе браузер не увидит изменений."
            ], "Открыть DNS", FaqAction.OpenDns),
            new("В мобильном интернете ничего не помогает",
            [
                "Некоторые мобильные операторы включают «белые списки»: доступны только разрешённые сайты.",
                "Обход блокировок с этим не справится, это ограничение сети, а не блокировка отдельных сайтов."
            ]),
            new("Видео грузится медленно или с паузами",
            [
                "Попробуйте другую стратегию: они по-разному работают у разных провайдеров.",
                "Проверьте, нет ли включённого VPN параллельно с Zapret."
            ], "Открыть Сервисы", FaqAction.OpenServices)
        ]),
        new("Как пользоваться NetFix", "LucideLayers", ["нетфикс", "netfix", "кнопка", "настройки", "лог", "стратегия"],
        [
            new("service.bat сразу закрывается, а проверка стратегий падает мгновенно",
            [
                "Одна из известных причин - на компьютере вручную скрывали системные папки Windows. Верните их как было и перезагрузите ПК.",
                "Если антивирус сообщал о блокировке файлов Zapret, восстановите их из карантина и добавьте C:\\Zapret в исключения.",
                "После этого переустановите компоненты, если файлы были удалены."
            ]),
            new("Какой Zapret лучше: 1 или 2",
            [
                "Начните с Zapret 2. В нём новые стратегии, он лучше справляется со свежими блокировками и умеет режим YouTube WS для видео.",
                "Zapret 1 - запасной вариант. Переходите на него, если с Zapret 2 у вас ничего не заработало даже после «Проверить все стратегии».",
                "Переключается в настройках, раздел «Zapret». У каждой версии свои стратегии и свои списки, поэтому после смены выберите стратегию заново."
            ], "Открыть настройки", FaqAction.OpenSettings),
            new("Чем «Быстро» отличается от «Полностью»",
            [
                "«Быстро» - режим по умолчанию: большая кнопка сразу запускает Zapret и TgWsProxy. Если стратегия ещё не выбрана, откроется окно выбора.",
                "«Полностью» - старый режим с проверкой сети перед запуском. Он больше не поддерживается, пользуйтесь «Быстро».",
                "Переключается в настройках, раздел «Главная кнопка»."
            ], "Открыть настройки", FaqAction.OpenSettings),
            new("Как включить только Telegram или только Discord",
            [
                "В «Сервисах» Zapret и TgWsProxy включаются отдельными переключателями.",
                "Чтобы большая кнопка запускала только одно, выключите лишнее в настройках, раздел «Компоненты»."
            ], "Открыть Сервисы", FaqAction.OpenServices),
            new("Как сменить стратегию",
            [
                "Откройте «Сервисы» и нажмите строку «Стратегия», появится список проверенных вариантов.",
                "Список пустой или ничего не работает - запустите «Проверить все стратегии»."
            ], "Открыть Сервисы", FaqAction.OpenServices),
            new("Что такое игровой фильтр и обход по IP-адресам",
            [
                "Игровой фильтр пропускает через обход трафик игр и голосовых чатов. Включайте, если в Discord нет звука или игра не подключается.",
                "Обход по IP-адресам (IPSet) нужен для сайтов и игр, которые обход не узнаёт по названию. «По списку» добавляет адреса из базы, «Все IP» - крайний вариант, от него часть сайтов может перестать работать.",
                "Оба находятся в «Сервисах» → «Дополнительно»."
            ], "Открыть Сервисы", FaqAction.OpenServices),
            new("Как откатить версию Zapret",
            [
                "«Сервисы» → «Версии и откат».",
                "Выберите нужную версию и нажмите «Установить». Перед установкой NetFix сохранит резервную копию."
            ], "Открыть Сервисы", FaqAction.OpenServices),
            new("Где посмотреть, что пошло не так",
            [
                "Внизу главного экрана есть строка «Лог». Нажмите на неё, откроется подробный журнал.",
                "Если пишете в поддержку, приложите строки из лога, так проблему найдут быстрее."
            ], "Открыть лог", FaqAction.OpenLog),
            new("Как запускать NetFix вместе с Windows",
            [
                "Настройки → «Запуск» → «Запускать NetFix вместе с Windows».",
                "Там же можно сворачивать NetFix в трей при запуске и выбрать, запускать ли Zapret и TgWsProxy."
            ], "Открыть настройки", FaqAction.OpenSettings)
        ]),
        new("Общее", "LucideInfo", ["общее", "антивирус", "пинг", "vpn", "впн", "ошибка"],
        [
            new("Zapret не запускается",
            [
                "Откройте «Сервисы» и нажмите внизу «Исправить службу», NetFix запустит service.bat из папки Zapret и перезапустит Zapret с выбранной стратегией.",
                "Не помогло - попробуйте другую версию: настройки → «Zapret», переключитесь между Zapret 1 и Zapret 2.",
                "Подробности ошибки - в логе на главном экране."
            ], "Открыть Сервисы", FaqAction.OpenServices),
            new("Антивирус удаляет или блокирует файлы Zapret",
            [
                "Zapret использует драйвер WinDivert, и некоторые антивирусы считают его подозрительным.",
                "Добавьте папку C:\\Zapret в исключения антивируса, затем в «Сервисах» нажмите «Исправить службу»."
            ]),
            new("Влияет ли NetFix на пинг в играх",
            [
                "Нет. Zapret работает только с заблокированными сервисами, пинг в играх не меняется.",
                "Если игра подключается через заблокированные сервера, включите игровой фильтр в «Дополнительно»."
            ]),
            new("Можно ли пользоваться вместе с VPN",
            [
                "Лучше не включать одновременно: VPN и Zapret мешают друг другу.",
                "Если VPN нужен, исключите из него нужные приложения или выключайте Zapret на время работы VPN."
            ]),
            new("Как исключить приложение из VPN-туннеля в Happ",
            [
                "Откройте Happ → «Настройки правил» (Routing).",
                "В блоке прямого выхода (Direct) добавьте имя процесса, например Discord.exe или msedge.exe.",
                "Сохраните - трафик этого приложения пойдёт напрямую, мимо VPN."
            ])
        ])
    ];

    private static readonly (int Section, int Question)[] FaqPopular = [(2, 0), (2, 5), (3, 1), (0, 0), (1, 0)];

    private void FaqNavBtn_Click(object s, RoutedEventArgs e)
    {
        if (FaqPage.IsVisible)
        {
            if (_faqView != FaqView.Home) ReturnToFaqHome();
            return;
        }

        StopConnectionAnalysis();
        StopGame();
        StopEditorRecording();

        MainPage.Visibility = Visibility.Collapsed;
        GamePage.Visibility = Visibility.Collapsed;
        DiagPage.Visibility = Visibility.Collapsed;
        ModsPage.Visibility = Visibility.Collapsed;
        FaqPage.Visibility = Visibility.Visible;
        FaqNavBtn.Foreground = NetFix.Services.ThemeService.WhiteBrush;
        GameNavBtn.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x88, 0x88, 0x88));
        DiagNavBtn.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x88, 0x88, 0x88));
        ModsNavBtn.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x88, 0x88, 0x88));
        SetCornerGlow(FaqCornerGlow);
        FaqSearchBox.Text = "";
        ShowFaqHome();
        PlayPageEnterAnimation(FaqPage, FaqCornerGlow, 18, 0.34);
    }

    private void FaqBackBtn_Click(object s, RoutedEventArgs e)
    {
        if (_faqView == FaqView.Home)
        {
            CloseFaqPage();
            return;
        }
        if (_faqView == FaqView.Search)
        {
            FaqSearchBox.Text = "";
            return;
        }
        ReturnToFaqHome();
    }

    private void ReturnToFaqHome()
    {
        _faqSection = null;
        if (FaqSearchBox.Text.Length > 0) FaqSearchBox.Text = "";
        else ShowFaqHome();
    }

    private void CloseFaqPage()
    {
        FaqPage.Visibility = Visibility.Collapsed;
        MainPage.Visibility = Visibility.Visible;
        FaqNavBtn.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x88, 0x88, 0x88));
        PlayEnterAnimation(MainPage, 0, 0.26);
    }

    private static void PlayPageEnterAnimation(System.Windows.Controls.Panel page, UIElement glow, double offset, double seconds)
    {
        foreach (UIElement child in page.Children)
            if (!ReferenceEquals(child, glow) && child is FrameworkElement element)
                PlayEnterAnimation(element, offset, seconds);
    }

    private static void PlayEnterAnimation(FrameworkElement element, double offset, double seconds)
    {
        var duration = TimeSpan.FromSeconds(seconds);
        if (offset > 0)
        {
            if (element.RenderTransform is not TranslateTransform shift)
            {
                shift = new TranslateTransform();
                element.RenderTransform = shift;
            }
            var slide = new DoubleAnimationUsingKeyFrames();
            slide.KeyFrames.Add(new DiscreteDoubleKeyFrame(offset, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            slide.KeyFrames.Add(new SplineDoubleKeyFrame(0, KeyTime.FromTimeSpan(duration), PanelOpenSpline));
            shift.BeginAnimation(TranslateTransform.YProperty, slide);
        }
        element.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseOut } });
    }

    private void FaqSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        string query = FaqSearchBox.Text.Trim();
        FaqSearchPlaceholder.Visibility = FaqSearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        FaqSearchClearBtn.Visibility = FaqSearchBox.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (query.Length == 0)
        {
            if (_faqView == FaqView.Search)
            {
                if (_faqSection is { } section) ShowFaqSection(section);
                else ShowFaqHome();
            }
            return;
        }
        ShowFaqSearch(query);
    }

    private void FaqSearchClearBtn_Click(object sender, RoutedEventArgs e)
    {
        FaqSearchBox.Text = "";
        FaqSearchBox.Focus();
    }

    private void SetFaqView(FaqView view, string title)
    {
        bool changed = _faqView != view || view == FaqView.Section;
        _faqView = view;
        if (changed && FaqPage.IsVisible)
        {
            PlayEnterAnimation(FaqContainer, 12, 0.28);
            PlayEnterAnimation(FaqHeaderTitle, 0, 0.22);
        }
        FaqHeaderTitle.Text = title;
        FaqContainer.Children.Clear();
        FaqScroll.ScrollToTop();
    }

    private void ShowFaqHome()
    {
        SetFaqView(FaqView.Home, "Частые вопросы");
        _faqSection = null;

        FaqContainer.Children.Add(FaqGroupHeader("РАЗДЕЛЫ", first: true));
        var topRow = new UniformGrid { Columns = 3, Margin = new Thickness(-5, 0, -5, 0) };
        var bottomRow = new UniformGrid { Columns = 2, Margin = new Thickness(-5, 0, -5, 0) };
        for (int i = 0; i < FaqSections.Length; i++)
            (i < 3 ? topRow : bottomRow).Children.Add(FaqCategoryTile(i, FaqSections[i]));
        FaqContainer.Children.Add(topRow);
        FaqContainer.Children.Add(bottomRow);

        FaqContainer.Children.Add(FaqGroupHeader("ЧАЩЕ ВСЕГО ИЩУТ"));
        var popular = new StackPanel();
        foreach (var (sectionIndex, questionIndex) in FaqPopular)
        {
            if (popular.Children.Count > 0) popular.Children.Add(FaqSeparator());
            popular.Children.Add(FaqQuestionItem(FaqSections[sectionIndex].Questions[questionIndex], FaqSections[sectionIndex].Title));
        }
        FaqContainer.Children.Add(GlowGroup(popular));

        FaqContainer.Children.Add(FaqGroupHeader("NETFIX MOBILE"));
        FaqContainer.Children.Add(FaqMobileCard());

        FaqContainer.Children.Add(FaqGroupHeader("НЕ НАШЛИ ОТВЕТ?"));
        var help = new StackPanel();
        help.Children.Add(FaqLinkRow("TelegramLogoIcon", "Написать в поддержку в Telegram", "Поможем разобраться с проблемой", OpenSupportTelegram));
        help.Children.Add(FaqSeparator());
        help.Children.Add(FaqLinkRow("GitHubMarkIcon", "Создать обращение на GitHub NetFix", "Опишите проблему или предложите идею",
            () => OpenUrl("https://github.com/rupleide/NetFix/issues")));
        help.Children.Add(FaqSeparator());
        help.Children.Add(FaqLinkRow("LucideBookOpen", "База решений Flowseal на GitHub", "Сотни разобранных проблем с Zapret и TgWsProxy",
            () => OpenUrl("https://github.com/Flowseal/zapret-discord-youtube/issues")));
        FaqContainer.Children.Add(GlowGroup(help));
    }

    private void ShowFaqSection(FaqSection section)
    {
        SetFaqView(FaqView.Section, section.Title);
        _faqSection = section;
        int index = Array.IndexOf(FaqSections, section);
        var tint = FaqTints[Math.Max(0, index)];
        FaqContainer.Children.Add(FaqSectionHero(section, tint));
        FaqContainer.Children.Add(FaqGroupHeader("ВОПРОСЫ"));
        var list = new StackPanel();
        foreach (var question in section.Questions)
        {
            if (list.Children.Count > 0) list.Children.Add(FaqSeparator());
            list.Children.Add(FaqQuestionItem(question, null));
        }
        var group = FaqGroup(list);
        AddCardGlow(group, TileGlow(tint, 24));
        FaqContainer.Children.Add(group);
    }

    private void ShowFaqSearch(string query)
    {
        SetFaqView(FaqView.Search, "Поиск");
        var words = query.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var list = new StackPanel();
        int found = 0;
        foreach (var section in FaqSections)
        {
            string sectionText = (section.Title + " " + string.Join(' ', section.Keywords)).ToLowerInvariant();
            foreach (var question in section.Questions)
            {
                string text = (question.Question + " " + string.Join(' ', question.Steps)).ToLowerInvariant() + " " + sectionText;
                if (!words.All(text.Contains)) continue;
                if (list.Children.Count > 0) list.Children.Add(FaqSeparator());
                list.Children.Add(FaqQuestionItem(question, section.Title));
                found++;
            }
        }

        if (found == 0)
        {
            FaqContainer.Children.Add(new TextBlock
            {
                Text = "Ничего не нашлось. Попробуйте другое слово или напишите в поддержку.",
                FontFamily = (FontFamily)FindResource("FontText"),
                FontSize = 13.5,
                Foreground = (Brush)FindResource("BrushTextSecondary"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(8, 4, 8, 0)
            });
            return;
        }

        FaqContainer.Children.Add(FaqGroupHeader($"НАЙДЕНО: {found}", first: true));
        FaqContainer.Children.Add(GlowGroup(list));
    }

    private const double FaqBannerAspect = 1892.0 / 882.0;

    private FrameworkElement FaqBannerImage(double radius)
    {
        var picture = new System.Windows.Shapes.Rectangle { RadiusX = radius, RadiusY = radius };
        var image = LoadFaqImage("netfix_mobile_banner.jpg");
        if (image is not null)
            picture.Fill = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
        RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
        var frame = new System.Windows.Shapes.Rectangle
        {
            RadiusX = radius, RadiusY = radius,
            Stroke = (Brush)FindResource("BrushBorder"), StrokeThickness = 1,
            IsHitTestVisible = false
        };
        var host = new Grid { Children = { picture, frame } };
        host.SizeChanged += (_, e) =>
        {
            if (e.WidthChanged)
                host.Height = Math.Round(e.NewSize.Width / FaqBannerAspect);
        };
        return host;
    }

    private Button FaqMobileCard()
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(236) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        grid.Children.Add(FaqBannerImage(14));

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 12, 0) };
        text.Children.Add(FaqText("NetFix Mobile", 15, primary: true));
        text.Children.Add(FaqText("Обход блокировок и прокси для Telegram на телефоне и Smart TV. Одна кнопка, как на компьютере.", 12.5, primary: false, top: 4));
        text.Children.Add(FaqText("Android 8.0+ · бесплатно · открытый код", 12, primary: false, top: 8));
        ((TextBlock)text.Children[2]).Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x71, 0x71, 0x7A));
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var chevron = FaqChevron();
        Grid.SetColumn(chevron, 2);
        grid.Children.Add(chevron);

        var btn = new Button { Style = (Style)FindResource("GameTileButton"), Tag = GrayTileGlow(), Padding = new Thickness(8, 8, 16, 8), Content = grid };
        WindowChrome.SetIsHitTestVisibleInChrome(btn, true);
        btn.Click += (_, _) => ShowFaqMobile();
        return btn;
    }

    private void ShowFaqMobile()
    {
        SetFaqView(FaqView.Mobile, "NetFix Mobile");
        FaqContainer.Children.Add(FaqBannerImage(20));

        var row = new Grid { Margin = new Thickness(16, 14, 14, 14) };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
        info.Children.Add(FaqText("NetFix для Android и Smart TV", 14.5, primary: true));
        info.Children.Add(FaqText("Сам проверяет сеть, подбирает настройку под провайдера и запускает обход одним нажатием. Управляется пальцем и пультом.", 12.5, primary: false, top: 3));
        row.Children.Add(info);
        var download = new Button { Style = (Style)FindResource("PillButton"), VerticalAlignment = VerticalAlignment.Center };
        download.Content = new TextBlock { Text = "Скачать на GitHub" };
        WindowChrome.SetIsHitTestVisibleInChrome(download, true);
        download.Click += (_, _) => OpenUrl("https://github.com/rupleide/NetFixMobile/releases/latest");
        Grid.SetColumn(download, 1);
        row.Children.Add(download);
        FaqContainer.Children.Add(GlowGroup(row, topMargin: 12, padding: 0));

        FaqContainer.Children.Add(FaqGroupHeader("ТРЕБОВАНИЯ"));
        var req = new StackPanel();
        req.Children.Add(FaqInfoRow("LucideSmartphone", "Android 8.0 и новее"));
        req.Children.Add(FaqSeparator());
        req.Children.Add(FaqInfoRow("LucideMonitorPlay", "Телефоны, планшеты, ТВ-приставки, Android TV и Google TV"));
        req.Children.Add(FaqSeparator());
        req.Children.Add(FaqInfoRow("LucideShield", "При первом запуске Android попросит разрешить VPN, так работает обход"));
        FaqContainer.Children.Add(GlowGroup(req));
    }

    private Grid FaqInfoRow(string iconKey, string text)
    {
        var row = new Grid { Margin = new Thickness(10, 0, 10, 0), MinHeight = 46 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.Children.Add(FaqIcon(iconKey));
        var label = FaqText(text, 13.5, primary: true);
        label.VerticalAlignment = VerticalAlignment.Center;
        label.Margin = new Thickness(0, 8, 0, 8);
        Grid.SetColumn(label, 1);
        row.Children.Add(label);
        return row;
    }

    private bool _cornerGlowConnected;
    private BitmapSource? _cornerGlowWhite;
    private BitmapSource? _cornerGlowGreen;
    private static readonly Color CornerGlowGreenTint = NetFix.Services.ThemeService.IsLight ? Color.FromRgb(0x2E, 0x94, 0x55) : Color.FromRgb(0x22, 0xC5, 0x5E);

    private BitmapSource CornerGlowFor(bool connected)
    {
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        return connected
            ? _cornerGlowGreen ??= CreateCornerGlow(scale, CornerGlowGreenTint)
            : _cornerGlowWhite ??= CreateCornerGlow(scale);
    }

    private void SetCornerGlow(System.Windows.Controls.Image glow) => glow.Source = CornerGlowFor(_cornerGlowConnected);

    private void UpdateCornerGlows(bool connected)
    {
        if (_cornerGlowConnected == connected) return;
        _cornerGlowConnected = connected;
        var next = CornerGlowFor(connected);
        foreach (var glow in new[] { FaqCornerGlow, DiagCornerGlow, ModsCornerGlow, GameCornerGlow })
        {
            if (glow.Source is null || !glow.IsVisible)
            {
                if (glow.Source is not null) glow.Source = next;
                continue;
            }
            var fadeOut = new DoubleAnimation(0, TimeSpan.FromSeconds(0.25)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseIn } };
            fadeOut.Completed += (_, _) =>
            {
                glow.Source = next;
                glow.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(0.45)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseOut } });
            };
            glow.BeginAnimation(OpacityProperty, fadeOut);
        }
    }

    private static BitmapSource CreateCornerGlow(double scale, Color? tint = null) =>
        Controls.CornerGlow.Create(scale, tint);

    private static BitmapImage? LoadFaqImage(string fileName)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = new Uri($"pack://application:,,,/Assets/Screenshots/{fileName}", UriKind.Absolute);
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"FAQ image {fileName}: {ex.Message}");
            return null;
        }
    }

    private void OpenSupportTelegram()
    {
        try
        {
            NetFix.Services.UserLauncher.Open("tg://resolve?domain=sofirka_hanabi");
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"tg:// не открылся: {ex.Message}");
            OpenUrl("https://t.me/sofirka_hanabi");
        }
    }

    private void RunFaqAction(FaqAction action)
    {
        switch (action)
        {
            case FaqAction.OpenServices:
                CloseFaqPage();
                ServicesBtn_Click(this, new RoutedEventArgs());
                break;
            case FaqAction.OpenSettings:
                CloseFaqPage();
                OpenSettings();
                break;
            case FaqAction.OpenLog:
                CloseFaqPage();
                SetLogDrawerOpen(true);
                break;
            case FaqAction.OpenHostsMods:
                ModsNavBtn_Click(this, new RoutedEventArgs());
                ChoiceHostsLists_Click(this, new RoutedEventArgs());
                break;
            case FaqAction.OpenYoutubeWs:
                CloseFaqPage();
                _ = OpenYoutubeWsSettingsAsync();
                break;
            case FaqAction.OpenDns:
                CloseFaqPage();
                _ = OpenDnsSettingsAsync();
                break;
        }
    }

    private static string FaqQuestionCount(int count) => (count % 10, count % 100) switch
    {
        (1, not 11) => $"{count} вопрос",
        (2 or 3 or 4, < 12 or > 14) => $"{count} вопроса",
        _ => $"{count} вопросов"
    };

    private TextBlock FaqText(string text, double size, bool primary, double top = 0) => new()
    {
        Text = text,
        FontFamily = (FontFamily)FindResource("FontText"),
        FontSize = size,
        FontWeight = primary ? FontWeights.SemiBold : FontWeights.Normal,
        Foreground = (Brush)FindResource(primary ? "BrushTextPrimary" : "BrushTextSecondary"),
        TextWrapping = TextWrapping.Wrap,
        LineHeight = size + 5,
        Margin = new Thickness(0, top, 0, 0)
    };

    private TextBlock FaqGroupHeader(string text, bool first = false) => new()
    {
        Text = text,
        FontFamily = (FontFamily)FindResource("FontText"),
        FontSize = 11.5,
        FontWeight = FontWeights.SemiBold,
        Foreground = (Brush)FindResource("BrushTextSecondary"),
        Margin = new Thickness(8, first ? 2 : 18, 0, 7)
    };

    private Border FaqGroup(UIElement content, double topMargin = 0, double padding = 4) => new()
    {
        Background = (Brush)FindResource("BrushSurface"),
        BorderBrush = (Brush)FindResource("BrushBorder"),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(20),
        Padding = new Thickness(padding),
        Margin = new Thickness(0, topMargin, 0, 0),
        Child = content
    };

    private static Border FaqSeparator() => new()
    {
        Height = 1,
        Background = new SolidColorBrush(NetFix.Services.ThemeService.Argb(0x14, 0xFF, 0xFF, 0xFF)),
        Margin = new Thickness(10, 0, 10, 0)
    };

    private FrameworkElement FaqIcon(string key, double size = 22)
    {
        var data = (Geometry)FindResource(key);
        var gray = (Brush)FindResource("BrushTextSecondary");
        if (!key.StartsWith("Lucide", StringComparison.Ordinal))
            return new Path { Data = data, Fill = gray, Width = size - 2, Height = size - 2, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center };
        return new Viewbox
        {
            Width = size,
            Height = size,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new Path
            {
                Data = data, Width = 24, Height = 24, Stroke = gray, StrokeThickness = 2,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round
            }
        };
    }

    private Viewbox FaqChevron(string key = "LucideChevronRight", RotateTransform? turn = null)
    {
        var box = new Viewbox
        {
            Width = 16,
            Height = 16,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0),
            RenderTransformOrigin = new System.Windows.Point(0.5, 0.5),
            Child = new Path
            {
                Data = (Geometry)FindResource(key), Width = 24, Height = 24,
                Stroke = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x8A, 0x8A, 0x93)), StrokeThickness = 2.2,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round
            }
        };
        if (turn is not null)
            box.RenderTransform = turn;
        else
        {
            box.Style = (Style)FindResource("RowChevron");
            box.RenderTransform = new TranslateTransform();
        }
        return box;
    }

    private Button FaqTile(string title, string subtitle, string iconKey, Action onClick)
    {
        var iconBox = new Border
        {
            Width = 40,
            Height = 40,
            CornerRadius = new CornerRadius(12),
            Background = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x26, 0x26, 0x26)),
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = new Grid { Children = { FaqIcon(iconKey, 20) }, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        };
        var stack = new StackPanel();
        stack.Children.Add(iconBox);
        stack.Children.Add(new TextBlock
        {
            Text = title, FontFamily = (FontFamily)FindResource("FontText"), FontSize = 14.5, FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("BrushTextPrimary"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 12, 0, 0)
        });
        stack.Children.Add(new TextBlock
        {
            Text = subtitle, FontFamily = (FontFamily)FindResource("FontText"), FontSize = 12.5,
            Foreground = (Brush)FindResource("BrushTextSecondary"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0)
        });

        var btn = new Button { Style = (Style)FindResource("FaqTileButton"), Margin = new Thickness(5, 0, 5, 10), Content = stack };
        WindowChrome.SetIsHitTestVisibleInChrome(btn, true);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private static readonly Color[] FaqTints =
    [
        NetFix.Services.ThemeService.Rgb(0x38, 0xBD, 0xF8),
        NetFix.Services.ThemeService.Rgb(0x81, 0x8C, 0xF8),
        NetFix.Services.ThemeService.Rgb(0xF8, 0x71, 0x71),
        NetFix.Services.ThemeService.Rgb(0xE4, 0xE4, 0xE7),
        NetFix.Services.ThemeService.Rgb(0xA7, 0x8B, 0xFA)
    ];

    private FrameworkElement FaqTintedIcon(string key, double size, Color tint, double opacity = 1)
    {
        var data = (Geometry)FindResource(key);
        var brush = new SolidColorBrush(tint);
        brush.Freeze();
        if (!key.StartsWith("Lucide", StringComparison.Ordinal))
            return new Path { Data = data, Fill = brush, Width = size, Height = size, Stretch = Stretch.Uniform, Opacity = opacity, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false };
        return new Viewbox
        {
            Width = size, Height = size, Opacity = opacity, IsHitTestVisible = false,
            Child = new Path
            {
                Data = data, Width = 24, Height = 24, Stroke = brush, StrokeThickness = 2,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round
            }
        };
    }

    private static Brush FaqTintFill(Color tint, byte alpha)
    {
        var brush = new SolidColorBrush(Color.FromArgb(alpha, tint.R, tint.G, tint.B));
        brush.Freeze();
        return brush;
    }

    private Button FaqCategoryTile(int index, FaqSection section)
    {
        var tint = FaqTints[index];
        var iconBox = new Border
        {
            Width = 40, Height = 40, CornerRadius = new CornerRadius(12), HorizontalAlignment = HorizontalAlignment.Left,
            Background = FaqTintFill(tint, 0x2A),
            Child = new Grid { Children = { FaqTintedIcon(section.IconKey, 20, tint) }, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        };
        var watermark = FaqTintedIcon(section.IconKey, 72, tint, 0.09);
        watermark.HorizontalAlignment = HorizontalAlignment.Right;
        watermark.VerticalAlignment = VerticalAlignment.Top;
        Grid.SetRowSpan(watermark, 2);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 12, 0, 0) };
        var title = FaqText(section.Title, 14.5, primary: true);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        text.Children.Add(title);
        text.Children.Add(FaqText(FaqQuestionCount(section.Questions.Length), 12.5, primary: false, top: 2));
        Grid.SetRow(text, 1);

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(watermark);
        grid.Children.Add(iconBox);
        grid.Children.Add(text);

        var btn = new Button
        {
            Style = (Style)FindResource("GameTileButton"), Tag = TileGlow(tint, 28), Content = grid,
            Padding = new Thickness(16, 14, 14, 14), Margin = new Thickness(5, 0, 5, 10)
        };
        WindowChrome.SetIsHitTestVisibleInChrome(btn, true);
        btn.Click += (_, _) => ShowFaqSection(section);
        return btn;
    }

    private Border FaqSectionHero(FaqSection section, Color tint)
    {
        var iconBox = new Border
        {
            Width = 56, Height = 56, CornerRadius = new CornerRadius(16), VerticalAlignment = VerticalAlignment.Center,
            Background = FaqTintFill(tint, 0x2A),
            Child = new Grid { Children = { FaqTintedIcon(section.IconKey, 28, tint) }, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
        var title = FaqText(section.Title, 20, primary: true);
        title.FontFamily = (FontFamily)FindResource("FontAccent");
        title.FontWeight = FontWeights.Bold;
        text.Children.Add(title);
        text.Children.Add(FaqText($"{FaqQuestionCount(section.Questions.Length)} · нажмите на вопрос, чтобы раскрыть ответ", 12.5, primary: false, top: 3));
        Grid.SetColumn(text, 1);

        var watermark = FaqTintedIcon(section.IconKey, 96, tint, 0.08);
        watermark.HorizontalAlignment = HorizontalAlignment.Right;
        watermark.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumnSpan(watermark, 2);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.Children.Add(watermark);
        grid.Children.Add(iconBox);
        grid.Children.Add(text);

        var card = FaqGroup(grid, padding: 18);
        AddCardGlow(card, TileGlow(tint, 28));
        return card;
    }

    private Button FaqLinkRow(string iconKey, string title, string subtitle, Action onClick)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(FaqIcon(iconKey));

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(FaqText(title, 14, primary: true));
        text.Children.Add(FaqText(subtitle, 12.5, primary: false, top: 2));
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var chevron = FaqChevron();
        Grid.SetColumn(chevron, 2);
        grid.Children.Add(chevron);

        var btn = new Button { Style = (Style)FindResource("FaqRowButton"), Content = grid };
        WindowChrome.SetIsHitTestVisibleInChrome(btn, true);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private static void SetRowHoverSuppressed(Button row, bool suppressed)
    {
        void Apply()
        {
            if (row.Template?.FindName("HoverLayer", row) is not Border layer) return;
            if (layer.ReadLocalValue(Border.BackgroundProperty) is not SolidColorBrush brush)
            {
                brush = new SolidColorBrush(layer.Background is SolidColorBrush source ? source.Color : NetFix.Services.ThemeService.Argb(0x08, 0xFF, 0xFF, 0xFF));
                layer.Background = brush;
            }
            brush.BeginAnimation(Brush.OpacityProperty, new DoubleAnimation(suppressed ? 0 : 1, TimeSpan.FromSeconds(suppressed ? 0.1 : 0.075)));
        }
        if (row.IsLoaded) Apply();
        else row.Loaded += (_, _) => Apply();
    }

    private StackPanel FaqQuestionItem(FaqQuestion question, string? sectionCaption)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(FaqText(question.Question, 14, primary: true));
        if (sectionCaption is not null)
            text.Children.Add(FaqText(sectionCaption, 12, primary: false, top: 2));
        grid.Children.Add(text);

        var turn = new RotateTransform(0);
        var nudge = new TranslateTransform();
        var chevron = FaqChevron("LucideChevronDown", turn);
        chevron.RenderTransform = new TransformGroup { Children = { nudge, turn } };
        Grid.SetColumn(chevron, 1);
        grid.Children.Add(chevron);

        var header = new Button { Style = (Style)FindResource("FaqRowButton"), Content = grid };
        WindowChrome.SetIsHitTestVisibleInChrome(header, true);
        header.MouseEnter += (_, _) => nudge.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(3, TimeSpan.FromSeconds(0.18)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        header.MouseLeave += (_, _) => nudge.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(0, TimeSpan.FromSeconds(0.22)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });

        var answer = new StackPanel { Margin = new Thickness(10, 0, 10, 14) };
        for (int i = 0; i < question.Steps.Length; i++)
        {
            var row = new Grid { Margin = new Thickness(0, i == 0 ? 0 : 8, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(question.Steps.Length > 1 ? 22 : 0) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            if (question.Steps.Length > 1)
                row.Children.Add(FaqText($"{i + 1}.", 13, primary: false));
            var step = FaqText(question.Steps[i], 13, primary: false);
            step.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0xD4, 0xD4, 0xD8));
            Grid.SetColumn(step, 1);
            row.Children.Add(step);
            answer.Children.Add(row);
        }
        if (question.Action != FaqAction.None && question.ActionText is not null)
        {
            var action = new Button { Style = (Style)FindResource("OutlinePillButton"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) };
            action.Content = new TextBlock { Text = question.ActionText };
            WindowChrome.SetIsHitTestVisibleInChrome(action, true);
            var kind = question.Action;
            action.Click += (_, _) => RunFaqAction(kind);
            answer.Children.Add(action);
        }

        var answerHost = new Grid { ClipToBounds = true, Visibility = Visibility.Collapsed, Children = { answer } };

        bool expanded = false;
        header.Click += (_, _) =>
        {
            expanded = !expanded;
            SetRowHoverSuppressed(header, expanded);
            AnimateExpander(answerHost, expanded, animate: true);
            var rotate = new DoubleAnimationUsingKeyFrames();
            rotate.KeyFrames.Add(new SplineDoubleKeyFrame(expanded ? 180 : 0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.3)), PanelOpenSpline));
            turn.BeginAnimation(RotateTransform.AngleProperty, rotate);
        };

        return new StackPanel { Children = { header, answerHost } };
    }
}
