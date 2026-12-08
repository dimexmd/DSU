namespace DSU;

/// <summary>Russian / Romanian strings.</summary>
public static class Loc
{
    public static string Lang { get; set; } = "ru";

    public static string T(string key) =>
        S.TryGetValue(key, out var v) ? (Lang == "ro" ? v.ro : v.ru) : key;

    public static string F(string key, params object[] args) => string.Format(T(key), args);

    static readonly Dictionary<string, (string ru, string ro)> S = new()
    {
        ["app_title"] = ("DIMEX Software Updater", "DIMEX Software Updater"),

        ["nav_updates"] = ("Обновления", "Actualizări"),
        ["nav_all"] = ("Все программы", "Toate programele"),
        ["nav_unknown"] = ("Не опознаны", "Neidentificate"),
        ["nav_ignored"] = ("Игнорируемые", "Ignorate"),
        ["nav_log"] = ("Журнал", "Jurnal"),
        ["nav_settings"] = ("Настройки", "Setări"),

        ["hdr_updates_n"] = ("Доступно обновлений: {0}", "Actualizări disponibile: {0}"),
        ["hdr_no_updates"] = ("Всё обновлено", "Totul este actualizat"),
        ["hdr_all"] = ("Все программы: {0}", "Toate programele: {0}"),
        ["hdr_unknown"] = ("Не опознаны: {0}", "Neidentificate: {0}"),
        ["sub_unknown"] = ("Этих программ нет в winget. Ненужные можно скрыть: правый клик → «Игнорировать».",
                           "Aceste programe nu sunt în winget. Pe cele inutile le puteți ascunde: clic dreapta → „Ignoră”."),
        ["hdr_ignored"] = ("Игнорируемые: {0}", "Ignorate: {0}"),
        ["sub_ignored"] = ("Эти программы и их обновления скрыты. Правый клик → «Не игнорировать».",
                           "Aceste programe și actualizările lor sunt ascunse. Clic dreapta → „Nu mai ignora”."),
        ["hdr_log"] = ("Журнал", "Jurnal"),
        ["sub_log"] = ("Что, когда и каким способом обновлялось", "Ce, când și cum s-a actualizat"),
        ["hdr_settings"] = ("Настройки", "Setări"),
        ["sub_checked"] = ("Проверено: {0} · программ: {1}", "Verificat: {0} · programe: {1}"),
        ["sub_never"] = ("Ещё не проверялось", "Încă nu s-a verificat"),
        ["sub_checking"] = ("Идёт проверка…", "Se verifică…"),
        ["next_check"] = ("Следующая проверка: {0}", "Următoarea verificare: {0}"),

        ["btn_check"] = ("Проверить сейчас", "Verifică acum"),
        ["btn_update_all"] = ("Обновить все", "Actualizează tot"),
        ["btn_update_sel"] = ("Обновить выбранные", "Actualizează selectate"),
        ["search"] = ("Поиск программы", "Caută program"),

        ["col_name"] = ("Программа", "Program"),
        ["col_installed"] = ("Установлено", "Instalat"),
        ["col_available"] = ("Доступно", "Disponibil"),
        ["col_source"] = ("Источник", "Sursă"),
        ["col_status"] = ("Статус", "Stare"),
        ["col_scope"] = ("Тип установки", "Tip instalare"),
        ["col_publisher"] = ("Издатель", "Editor"),
        ["col_time"] = ("Время", "Ora"),
        ["col_method"] = ("Способ", "Metodă"),
        ["col_what"] = ("Что произошло", "Ce s-a întâmplat"),
        ["col_result"] = ("Итог", "Rezultat"),

        ["scope_Machine"] = ("Для всех", "Pentru toți"),
        ["scope_User"] = ("Для пользователя", "Pentru utilizator"),
        ["scope_Store"] = ("Microsoft Store", "Microsoft Store"),
        ["scope_Portable"] = ("Портативная", "Portabil"),

        ["st_Available"] = ("Доступно обновление", "Actualizare disponibilă"),
        ["st_Queued"] = ("В очереди", "În coadă"),
        ["st_Waiting"] = ("Ждёт: идёт другая установка", "Așteaptă: altă instalare în curs"),
        ["st_Running"] = ("Обновляется…", "Se actualizează…"),
        ["st_Done"] = ("Обновлено", "Actualizat"),
        ["st_Failed"] = ("Ошибка", "Eroare"),
        ["st_SelfUpdating"] = ("Обновляется сама", "Se actualizează singur"),

        ["res_ok"] = ("Успешно", "Reușit"),
        ["res_fail"] = ("Ошибка", "Eroare"),

        ["menu_update"] = ("Обновить", "Actualizează"),
        ["menu_ignore"] = ("Игнорировать", "Ignoră"),
        ["menu_unignore"] = ("Не игнорировать", "Nu mai ignora"),
        ["menu_self_on"] = ("Отметить: обновляется сама", "Marchează: se actualizează singur"),
        ["menu_self_off"] = ("Снять отметку «обновляется сама»", "Scoate marcajul „se actualizează singur”"),
        ["menu_copy_id"] = ("Копировать ID", "Copiază ID"),
        ["menu_hide"] = ("Игнорировать (скрыть из «Не опознаны»)", "Ignoră (ascunde din „Neidentificate”)"),
        ["x_hidden"] = ("Скрыта из «Не опознаны»", "Ascuns din „Neidentificate”"),
        ["menu_open_folder"] = ("Открыть папку программы", "Deschide dosarul programului"),

        ["close_heading"] = ("Выйти из DIMEX Software Updater?", "Ieșiți din DIMEX Software Updater?"),
        ["close_text"] = ("После выхода проверки по расписанию и уведомления остановятся до следующего запуска DSU.",
                          "După ieșire, verificările programate și notificările se opresc până la următoarea pornire DSU."),
        ["close_exit"] = ("Выйти", "Ieșire"),
        ["close_cancel"] = ("Отмена", "Anulare"),
        ["close_remember"] = ("Больше не спрашивать", "Nu mai întreba"),
        ["set_close"] = ("При нажатии ✕", "La apăsarea ✕"),
        ["set_close_ask"] = ("Спрашивать перед выходом", "Întreabă înainte de ieșire"),
        ["set_close_exit"] = ("Выходить без вопроса", "Ieși fără întrebare"),
        ["tray_open"] = ("Открыть", "Deschide"),
        ["tray_check"] = ("Проверить сейчас", "Verifică acum"),
        ["tray_exit"] = ("Выход", "Ieșire"),
        ["notify_title"] = ("Доступно обновлений: {0}", "Actualizări disponibile: {0}"),
        ["notify_more"] = ("и ещё {0}", "și încă {0}"),

        ["ask_close_title"] = ("Закрыть программы?", "Închidem programele?"),
        ["ask_close"] = ("Эти программы сейчас открыты и могут помешать обновлению:\n\n{0}\n\nЗакрыть их? Несохранённые данные могут потеряться.\n\n«Нет» — обновлять, не закрывая.",
                         "Aceste programe sunt deschise și pot împiedica actualizarea:\n\n{0}\n\nLe închidem? Datele nesalvate se pot pierde.\n\n„Nu” — actualizăm fără a le închide."),

        ["err_no_winget"] = ("winget не найден. Установите «Установщик приложений» (App Installer) из Microsoft Store.",
                             "winget nu a fost găsit. Instalați „App Installer” din Microsoft Store."),
        ["err_unexpected"] = ("Произошла ошибка: {0}\n\nDSU продолжит работу. Подробности записаны в файл:\n{1}\n\nПришлите его, если ошибка повторится.",
                              "A apărut o eroare: {0}\n\nDSU continuă să funcționeze. Detaliile sunt în fișierul:\n{1}\n\nTrimiteți-l dacă eroarea se repetă."),
        ["err_check"] = ("Ошибка проверки: {0}", "Eroare la verificare: {0}"),

        // Explanations (journal "What" column)
        ["x_ok"] = ("Обновлено через winget", "Actualizat prin winget"),
        ["x_reboot"] = ("Обновлено, нужна перезагрузка", "Actualizat, este necesară repornirea"),
        ["x_busy_wait"] = ("Занята другая установка, ждём…", "Altă instalare în curs, așteptăm…"),
        ["x_busy_retry"] = ("Занята другая установка (1618), повтор через 1 мин (попытка {0})", "Altă instalare în curs (1618), reîncercare peste 1 min (încercarea {0})"),
        ["x_busy_ok"] = ("Была занята другая установка, после ожидания обновлено", "Altă instalare era în curs; după așteptare s-a actualizat"),
        ["x_busy_fail"] = ("Другая установка так и не освободилась (1618)", "Cealaltă instalare nu s-a eliberat (1618)"),
        ["x_hash"] = ("Не совпал хэш установщика: файл на сайте новее записи в winget", "Hash-ul nu corespunde: fișierul de pe site e mai nou decât înregistrarea din winget"),
        ["x_notfound"] = ("Установщик не нашёл нужный файл (0x80070002). Возможно, программа установлена другим способом", "Instalatorul nu a găsit fișierul necesar (0x80070002). Posibil programul e instalat în alt mod"),
        ["x_noapplicable"] = ("winget не нашёл подходящего обновления для этой установки", "winget nu a găsit o actualizare potrivită pentru această instalare"),
        ["x_inuse"] = ("Программа запущена, файлы заняты", "Programul rulează, fișierele sunt ocupate"),
        ["x_cancel"] = ("Установка отменена", "Instalare anulată"),
        ["x_fatal"] = ("Установщик завершился с ошибкой (1603)", "Instalatorul a eșuat (1603)"),
        ["x_other_ver"] = ("Установлена другая версия этой программы (1638)", "Este instalată altă versiune a programului (1638)"),
        ["x_timeout"] = ("Установка не завершилась за 30 минут", "Instalarea nu s-a terminat în 30 de minute"),
        ["x_uac"] = ("Отменено: не получены права администратора", "Anulat: nu s-au primit drepturi de administrator"),
        ["x_worker"] = ("Помощник обновления завершился неожиданно", "Asistentul de actualizare s-a închis neașteptat"),
        ["x_unknown"] = ("Ошибка winget, код {0}", "Eroare winget, cod {0}"),

        ["set_lang"] = ("Язык", "Limba"),
        ["set_interval"] = ("Проверять каждые (часов)", "Verifică la fiecare (ore)"),
        ["set_autostart"] = ("Запускать вместе с Windows", "Pornește odată cu Windows"),
        ["set_notify"] = ("Уведомлять о новых обновлениях", "Notifică despre actualizări noi"),
        ["set_selfupd"] = ("Проверять обновления DIMEX Software Updater", "Verifică actualizările DIMEX Software Updater"),
        ["set_portable"] = ("Папки с портативными программами", "Dosare cu programe portabile"),
        ["btn_add"] = ("Добавить…", "Adaugă…"),
        ["btn_remove"] = ("Удалить", "Elimină"),
        ["set_data"] = ("Настройки хранятся в: {0}", "Setările sunt păstrate în: {0}"),
        ["set_version"] = ("Версия {0}", "Versiunea {0}"),

        ["self_new"] = ("Доступна новая версия DSU: {0}", "Este disponibilă o versiune nouă DSU: {0}"),
        ["btn_self_update"] = ("Обновить DSU", "Actualizează DSU"),
        ["btn_self_check"] = ("Проверить обновления DSU", "Verifică actualizările DSU"),
        ["self_latest"] = ("У вас последняя версия", "Aveți ultima versiune"),
        ["self_none"] = ("Релизов DSU на GitHub пока нет", "Încă nu există versiuni DSU pe GitHub"),
        ["self_err"] = ("Не удалось проверить: {0}", "Nu s-a putut verifica: {0}"),
        ["set_testbuilds"] = ("Получать тестовые версии DSU", "Primește versiunile de test DSU"),
        ["col_action"] = ("", ""),
        ["self_downloading"] = ("Обновление DSU до {0}: скачивание {1}%", "Actualizare DSU la {0}: descărcare {1}%"),
        ["self_restarting"] = ("DSU {0} скачан — перезапуск…", "DSU {0} descărcat — repornire…"),
        ["self_updated"] = ("DSU обновлён до версии {0}", "DSU a fost actualizat la versiunea {0}"),
        ["self_fail"] = ("Не удалось обновить DSU: {0}", "Nu s-a putut actualiza DSU: {0}"),

        ["job_running"] = ("Обновление {0} из {1}", "Actualizare {0} din {1}"),
        ["ph_queued"] = ("Подготовка…", "Pregătire…"),
        ["ph_download"] = ("Скачивание", "Descărcare"),
        ["ph_install"] = ("Установка…", "Instalare…"),

        ["set_sources"] = ("Источники обновлений", "Surse de actualizări"),
        ["src_winget"] = ("winget — основной каталог программ", "winget — catalogul principal de programe"),
        ["src_msstore"] = ("Microsoft Store (через winget)", "Microsoft Store (prin winget)"),
        ["src_github"] = ("GitHub — релизы open-source программ (в следующей версии)", "GitHub — versiuni ale programelor open-source (în versiunea următoare)"),
        ["src_scoop"] = ("Scoop — каталог портативных программ (в следующей версии)", "Scoop — catalog de programe portabile (în versiunea următoare)"),
        ["src_sites"] = ("Сайты производителей (в следующей версии)", "Site-urile producătorilor (în versiunea următoare)"),
        ["src_winget_ver"] = ("winget {0} · {1}", "winget {0} · {1}"),
        ["src_applied"] = ("Изменения применятся при следующей проверке", "Modificările se aplică la următoarea verificare"),
        ["x_self_skip"] = ("Обновляется сама, через winget не трогаем", "Se actualizează singur, nu folosim winget"),
    };
}
