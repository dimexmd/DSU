# DSU

Проект в src/DSU/DSU.csproj. Вход через Program.cs, интерфейс в MainForm.cs и ModernShell.cs. Поиск программ смотри в Scanner.cs и Programs.cs, источники в CustomSources.cs, Chocolatey.cs и VendorVersions.cs. CI использует .NET 10 и выпускает win-x64 с включённой средой выполнения и без неё.

Очередью управляет AppState.cs. Worker.cs выполняет системную часть с повышением прав. Если сама DSU запущена от администратора, LimitedWinget.cs использует связанный ограниченный токен той же учётной записи.

AppState.cs запускает поиск Windows Update отдельно от проверки приложений. CheckReport.cs измеряет время каждого источника. ScanPanel.cs возвращает список, пока поиск драйверов продолжается.
