using System.Globalization;
using System.Linq;
using Content.Shared._RMC14.CCVar;
using Content.Shared._RuCM.Balance;
using Content.Shared._RuCM.Qualifications;
using Content.Shared.CCVar;
using Robust.Shared.Configuration;

namespace Content.Server._RuMC14.Nexus;

/// <summary>Only these definitions have reviewed readers, constraints and application times.</summary>
internal sealed record NexusPortalVariable(CVarDef Definition, string Group, string Label, string Description,
    string Apply, double? Min = null, double? Max = null, string[]? Options = null)
{
    internal string Type => Definition.DefaultValue switch
    {
        bool => "boolean",
        int => "integer",
        float => "float",
        string when Options != null => "enum",
        string => "string",
        _ => throw new InvalidOperationException("Unsupported portal CVar definition"),
    };

    internal static string Format(object value) => value is bool flag
        ? flag ? "true" : "false"
        : Convert.ToString(value, CultureInfo.InvariantCulture)!;

    internal object? Parse(string? input, string[] modes)
    {
        if (input == null || input.Length > 512 || input.Any(char.IsControl))
            return null;

        var culture = CultureInfo.InvariantCulture;
        switch (Type)
        {
            case "boolean":
                return input switch { "true" => true, "false" => false, _ => null };
            case "integer":
                return int.TryParse(input, NumberStyles.AllowLeadingSign, culture, out var i)
                    && i >= Min && i <= Max ? i : null;
            case "float":
                return float.TryParse(input, NumberStyles.Float, culture, out var f)
                    && float.IsFinite(f) && f >= Min && f <= Max ? f : null;
            case "enum":
                return Options!.Contains(input) ? input : null;
            case "string" when Definition == CCVars.GamemodeLockPreset:
                var parts = input.Split(',');
                return input == "" || parts.Distinct().Count() == parts.Length && parts.All(modes.Contains)
                    ? input : null;
            case "string" when Definition == CCVars.SoftMaxNotice:
                return input.Length <= 160 && input.IndexOfAny(['[', ']', '<', '>']) < 0 ? input : null;
            default:
                return null;
        }
    }

    internal static bool Allowed(CVar flags) =>
        (flags & (CVar.CLIENT | CVar.CLIENTONLY | CVar.CONFIDENTIAL | CVar.CHEAT | CVar.NOT_CONNECTED)) == 0;

    internal static Dictionary<string, NexusPortalVariable> Create(IConfigurationManager config, string[] modes)
    {
        const string lobby = "Лобби";
        const string access = "Вход";
        const string votes = "Голосования";
        const string rotation = "Ротация";
        const string match = "Раунд";
        const string chat = "Чат";
        const string cleanup = "Очистка карты";
        const string hive = "Улей";
        const string sweep = "При следующей проверке каждые 5 секунд";
        const string boost = "При следующей выдаче ускорения";
        const string next = "Следующее лобби";
        const string ballot = "Следующее голосование";
        const string now = "Сразу";
        const string connection = "При следующем подключении";
        NexusPortalVariable[] reviewed =
        [
            new(CCVars.GameLobbyDuration, lobby, "Длительность лобби", "Базовое время до старта в секундах.", next, 30, 3600),
            new(RMCCVars.RMCLobbyMinimumPlayers, lobby, "Минимум игроков", "Порог запуска отсчёта и голосования. Ноль доступен при запуске с нулевым порогом.", "При проверке онлайна",
                config.GetCVar(RMCCVars.RMCLobbyMinimumPlayers) == 0 ? 0 : 1, 512),
            new(RMCCVars.RMCLobbyStartPaused, lobby, "Начинать с паузы", "Остановить новый таймер до решения администратора.", next),
            new(CCVars.VoteStartDelay, lobby, "Задержка голосования", "Секунды ожидания при недостаточном онлайне.", next, 0, 900),
            new(CCVars.VoteStartDelayMinPlayers, lobby, "Порог задержки", "Число игроков для немедленного начала голосования.", next, 1, 512),
            new(RMCCVars.RMCPatronLobbyMessageInitialDelaySeconds, lobby, "Первое сообщение спонсора", "Задержка первого показа в секундах после входа в лобби.", next, 0, 3600),
            new(RMCCVars.RMCPatronLobbyMessageTimeSeconds, lobby, "Интервал сообщений спонсоров", "Время между показами в секундах. Содержимое берётся из игры.", "После текущего интервала", 10, 3600),
            new(QualificationCVars.Enabled, access, "Квалификации GOVFOR", "Проверять квалификации в режиме Insurgency. Число мест рекрутов задаётся отдельно.", "При следующей проверке допуска"),
            new(GOVFORRecruitJob.Slots, access, "Места рекрутов GOVFOR", "Лимит мест в Insurgency с учётом занятых мест. Ноль закрывает набор.", "При следующем пересчёте мест", 0, 64),
            new(CCVars.SoftMaxPlayers, access, "Мягкий лимит онлайна", "Допуск для новых игроков с учётом исключений администрации.", connection, 1, 1024),
            new(CCVars.SoftMaxNotice, access, "Сообщение при заполнении", "До 160 символов без разметки. Пустая строка возвращает стандартный ответ.", connection, 0, 160),
            new(CCVars.GameServerFullReconnectDelay, access, "Повторный вход", "Секунды до повторного подключения к заполненному серверу.", connection, 1, 600),
            new(CCVars.GameDisallowLateJoins, access, "Запрет позднего входа", "Отключить присоединение к идущему раунду. Игра может сбросить значение.", now),
            new(CCVars.PanicBunkerEnabled, access, "Защита от рейда", "Включить проверку возраста аккаунта и игрового времени.", connection),
            new(CCVars.PanicBunkerShowReason, access, "Объяснять отказ во входе", "Показывать причину отказа при защите от рейда, если не задано отдельное сообщение.", connection),
            new(CCVars.PanicBunkerMinAccountAge, access, "Возраст аккаунта", "Минимальный возраст аккаунта в минутах при защите от рейда.", connection, 0, 525600),
            new(CCVars.PanicBunkerMinOverallMinutes, access, "Стаж игрока", "Минимум минут игры при защите от рейда.", connection, 0, 60000),
            new(CCVars.GameMapRotation, rotation, "Ротация базовых карт", "Использовать ротацию при выборе карты вне планет AU14.", "При выборе базовой карты"),
            new(CCVars.GameMapMemoryDepth, rotation, "История базовых карт", "Сколько карт помнит стандартный менеджер карт.", now, 1, 128),
            new(RMCCVars.RMCPlanetMapVoteExcludeLast, rotation, "История планет RuCM", "Исключать недавно сыгранные планеты при наличии альтернатив.", ballot, 0, 128),
            new(CCVars.VoteExcludeLastPlayed, rotation, "Исключать прошлый режим", "Скрыть сыгранный режим при наличии альтернатив.", ballot),
            new(CCVars.GamemodeLockPreset, rotation, "Доступные режимы", "Идентификаторы режимов через запятую без пробелов. Пустая строка снимает ограничение.", ballot),
            new(CCVars.GamemodeLockRounds, rotation, "Срок ограничения", "Число раундов с ограниченным выбором. Ноль означает без срока.", "При старте раунда", 0, 1000),
            new(CCVars.GameLobbyDefaultPreset, rotation, "Базовый режим", "Режим до применения результатов голосования.", "При следующей инициализации или сбросе режима",
                Options: modes.Append(CCVars.GameLobbyDefaultPreset.DefaultValue).Distinct().ToArray()),
            new(RuBalanceCVars.DistressBaseWeight, rotation, "Вес сигнала бедствия", "Исходный вес режима в ротации RuCM.", ballot, 0, 10),
            new(RuBalanceCVars.DistressWeightGrowth, rotation, "Прирост веса", "Увеличение веса сигнала бедствия при пропуске.", ballot, 0, 5),
            new(RuBalanceCVars.DistressMaximumMultiplier, rotation, "Множитель веса", "Предел множителя сигнала бедствия.", ballot, 1, 20),
            new(RuBalanceCVars.DistressGuaranteeAfter, rotation, "Гарантия режима", "Порог пропущенных раундов до гарантии сигнала бедствия.", ballot, 0, 100),
            new(CCVars.VoteEnabled, votes, "Голосования игроков", "Разрешить старт стандартных голосований игроками.", now),
            new(CCVars.VoteMapEnabled, votes, "Выбор карты", "Разрешить стандартное голосование за карту.", now),
            new(CCVars.VotePresetEnabled, votes, "Выбор режима", "Разрешить стандартное голосование за режим.", now),
            new(CCVars.VoteRestartEnabled, votes, "Голосование за рестарт", "Разрешить запрос перезапуска раунда игроками.", now),
            new(CCVars.VoteRestartMaxPlayers, votes, "Рестарт при малом онлайне", "При таком онлайне и ниже не требуется минимальная доля призраков для запуска голосования.", ballot, 0, 1024),
            new(CCVars.VoteRestartGhostPercentage, votes, "Доля призраков", "Порог в процентах для запуска голосования о рестарте при высоком онлайне.", ballot, 0, 100),
            new(CCVars.VoteRestartNotAllowedWhenAdminOnline, votes, "Защита от рестарта при администрации", "Блокировать результат голосования за рестарт в присутствии активного администратора.", "При подсчёте голосов"),
            new(CCVars.VoteRestartRequiredRatio, votes, "Доля за рестарт", "Минимальная доля голосов для перезапуска.", "При подсчёте голосов", 0.5, 1),
            new(CCVars.VoteCarryoverEnabled, votes, "Перенос результатов", "Учитывать прошлые результаты в поддерживающих перенос голосованиях того же типа.", ballot),
            new(CCVars.VoteTimerAlone, votes, "Голосование одного игрока", "Длительность стандартного голосования в секундах, если на сервере один игрок.", ballot, 5, 300),
            new(CCVars.VoteTimerRestart, votes, "Таймер рестарта", "Секунды на стандартное голосование за рестарт.", ballot, 10, 300),
            new(CCVars.VoteTimerMap, votes, "Таймер выбора карты", "Секунды на стандартное голосование за карту.", ballot, 10, 300),
            new(CCVars.VoteTimerPreset, votes, "Таймер выбора режима", "Секунды на голосование за режим.", ballot, 10, 300),
            new(CCVars.VotePlatoonDuration, votes, "Таймер выбора взвода", "Секунды на голосование за взвод AU14.", ballot, 10, 300),
            new(CCVars.VoteSameTypeTimeout, votes, "Интервал голосований", "Секунды ожидания перед повторным голосованием того же типа.", ballot, 10, 3600),
            new(CCVars.OocEnabled, chat, "Общий OOC", "Разрешить внеигровой чат. Изменение объявляется игрокам.", now),
            new(CCVars.OocEnableDuringRound, chat, "OOC в раунде", "Разрешить внеигровой чат во время раунда.", "При смене фазы"),
            new(CCVars.LoocEnabled, chat, "Локальный OOC", "Разрешить внеигровое общение поблизости. Изменение объявляется игрокам.", now),
            new(CCVars.DeadLoocEnabled, chat, "Локальный OOC для погибших", "Отключение перенаправляет сообщения погибших в чат мёртвых с исключением для модераторов. Изменение объявляется игрокам.", now),
            new(CCVars.CritLoocEnabled, chat, "Локальный OOC в критическом состоянии", "Разрешить писать в локальный OOC в критическом состоянии. Изменение объявляется игрокам.", now),
            new(CCVars.DeadChatEnabled, chat, "Чат мёртвых", "Разрешить отправку сообщений погибшими. Изменение объявляется игрокам.", now),
            new(CCVars.CritWhisper, chat, "Шёпот в критическом состоянии", "Переводить обычную речь потерявшего сознание персонажа в шёпот.", "При следующей реплике"),
            new(CCVars.SpentCasingDespawnTime, cleanup, "Уборка гильз", "Секунды после выброса гильзы. Ноль отключает уборку и упрощение физики. Уменьшение может сразу удалить старые гильзы.", sweep, 0, 86400),
            new(CCVars.LooseMagazineDespawnTime, cleanup, "Уборка пустых магазинов", "Секунды на земле для пустых съёмных магазинов. Ноль отключает уборку. Удалённые предметы не восстанавливаются.", sweep, 0, 86400),
            new(CCVars.TrashDespawnTime, cleanup, "Уборка мусора", "Секунды на земле для предметов с меткой мусора. Ноль отключает уборку. Удалённые предметы не восстанавливаются.", sweep, 0, 86400),
            new(CCVars.FoFTimeLimitMinutes, match, "Лимит Force on Force", "Время в минутах. Ноль оставляет значение прототипа.", "Следующий раунд", 0, 360),
            new(CCVars.FoFHotspotTicksToWin, match, "Победа за удержание зоны", "Число тактов удержания до победы. Ноль отключает условие. При снижении учитывается уже накопленный прогресс.", "При следующем начислении прогресса", 0, 10000),
            new(CCVars.FoFMaxGap, match, "Разница численности", "Максимальное преимущество стороны Force on Force по числу игроков.", "При выборе стороны", 0, 255),
            new(CCVars.ForceOnForceIdentificationMarkersEnabled, match, "Метки опознавания", "Разрешить опознавательные метки Force on Force.", now),
            new(CCVars.ShipMreLock, match, "Ограничение сухпайков на корабле", "Блокировать вскрытие пайков в начале раунда и пока в столовой есть еда. При захвате корабля действует исключение.", "При попытке открыть паёк"),
            new(CCVars.EnableWarshipAlertLights, match, "Световая сигнализация корабля", "Менять освещение корабля при тревогах. Отключение возвращает исходное освещение.", now),
            new(RMCCVars.RMCGhostCanBoo, match, "Призраки могут пугать", "Добавить действие испуга существующим и новым призракам.", now),
            new(RMCCVars.RMCForceEndHijackTimeMinutes, match, "Таймер захвата корабля", "Минуты до принудительного завершения после захвата. Запущенный таймер не пересчитывается.", "При следующем захвате", 1, 180),
            new(CCVars.HoldRoundEnd, match, "Удерживать конец раунда", "Приостановить автоматическое завершение до снятия ограничения.", now),
            new(RMCCVars.RMCQueenBuildingBoost, hive, "Ускорение строительства королевы", "Разрешить начальный бонус строительства. Изменение не снимает уже выданный бонус.", boost),
            new(RMCCVars.RMCQueenBuildingBoostDurationMinutes, hive, "Период ускорения", "Минуты от старта раунда. Сокращение может досрочно снять бонус, продление не возобновляет истёкший.", "При проверке времени раунда", 1, 180),
            new(RMCCVars.RMCQueenBuildingBoostSpeedMultiplier, hive, "Множитель времени строительства", "Коэффициент длительности строительства с бонусом. Чем меньше, тем быстрее.", boost, 0.25, 1),
            new(RMCCVars.RMCQueenBuildingBoostRemoteRange, hive, "Дальность улучшения", "Дальность удалённого улучшения построек с бонусом в игровых единицах.", boost, 1, 100),
        ];
        return reviewed.Where(v => Allowed(v.Definition.Flags)
            && config.IsCVarRegistered(v.Definition.Name)
            && Allowed(config.GetCVarFlags(v.Definition.Name))
            && config.GetCVarType(v.Definition.Name) == v.Definition.DefaultValue.GetType())
            .ToDictionary(v => v.Definition.Name, StringComparer.Ordinal);
    }
}
