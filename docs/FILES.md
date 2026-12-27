# Карта файлов Cat Cursor

В начале работы посмотрите [MainWindow.cs](../src/CatCursor/MainWindow.cs) для редактора или [PetHost.cs](../src/CatCursor/Desktop/PetHost.cs) для трея. Они работают в разных процессах. Команды и снимки настроек идут через именованный канал. Папки сборки и скачанные пакеты в список не входят.

```text
CatCursor.slnx
├── src
│   ├── CatCursor
│   │   ├── Controls       Общие элементы и галерея
│   │   ├── Editor         Внешность и поведение
│   │   ├── Profiles       Данные и сохранение
│   │   ├── Preview        Вращение и 3D-превью
│   │   ├── Window         Контуры окна
│   │   ├── Ipc            Связь между процессами
│   │   ├── Desktop        Питомец, курсор и трей
│   │   ├── Engine         Движение, модели и шейдер
│   │   ├── Native         Direct3D 12 на C++
│   │   └── Assets         Значки, изображения и строки
│   └── Setup              Установка и удаление
├── tests                  Четыре проекта проверок
├── docs                   Карта и снимки интерфейса
└── .github/workflows      Автоматическая сборка
```


## Корень репозитория

| Файл | Назначение |
|---|---|
| [README.md](../README.md) | Возможности форка и быстрый старт. |
| [CatCursor.slnx](../CatCursor.slnx) | Решение Visual Studio для приложения и четырёх тестовых проектов. Скрипты установки вынесены в папку Setup. |
| [WINUI-RU.md](../WINUI-RU.md) | Команды сборки, тестирования и подготовки установщика. |
| [CODE-STYLE-RU.md](../CODE-STYLE-RU.md) | Итоги аудита, принятые решения и границы проверок. |
| [.editorconfig](../.editorconfig) | Кодировка, отступы и правила форматирования. |
| [.gitignore](../.gitignore) | Исключения для результатов сборки, локальных настроек IDE и ключей. |
| [.github/workflows/windows.yml](../.github/workflows/windows.yml) | Проверка логики и сборка для Windows на GitHub Actions. |
| [docs/FILES.md](../docs/FILES.md) | Карта проекта, которую вы читаете. |
| [docs/behavior.png](../docs/behavior.png) | Снимок вкладки «Действия» в редакторе. |
| [docs/settings.png](../docs/settings.png) | Снимок нижней части настроек. |

## Запуск и сборка

`src/CatCursor/`

| Файл | Назначение |
|---|---|
| [CatCursor.WinUI.csproj](../src/CatCursor/CatCursor.WinUI.csproj) | Версия, зависимости, целевая Windows, архитектура x64 и публикация с включённым рантаймом. |
| [App.xaml](../src/CatCursor/App.xaml) | Подключение общих ресурсов WinUI и стилей. |
| [App.xaml.cs](../src/CatCursor/App.xaml.cs) | Разбор аргументов запуска. Выбор режима трея, редактора или восстановления курсора. |
| [MainWindow.cs](../src/CatCursor/MainWindow.cs) | Навигация, выбор питомца, координация страниц, передачи настроек и закрытия редактора. |
| [StudioControls.xaml](../src/CatCursor/StudioControls.xaml) | Шаблоны и стили элементов управления WinUI. |
| [app.manifest](../src/CatCursor/app.manifest) | Параметры запуска приложения и поддержка DPI. |
| [Direct12.targets](../src/CatCursor/Direct12.targets) | Сборка нативной библиотеки, компиляция HLSL в DXIL и подключение Agility SDK. |

## Общие элементы и страницы

`src/CatCursor/Controls/`

| Файл | Назначение |
|---|---|
| [Palette.cs](../src/CatCursor/Controls/Palette.cs) | Кисти для светлой, тёмной и контрастной тем. |
| [PetGallery.cs](../src/CatCursor/Controls/PetGallery.cs) | Плитки питомцев, отметка выбора и генерация миниатюр изменённых обликов. |
| [PrecisionSlider.cs](../src/CatCursor/Controls/PrecisionSlider.cs) | Ползунок с нитью и клубком, отрисовка диапазона и выбранной позиции. |
| [SettingsPage.cs](../src/CatCursor/Controls/SettingsPage.cs) | Общие параметры, частоты кадров, тема, сброс и версия приложения. |
| [StudioUi.cs](../src/CatCursor/Controls/StudioUi.cs) | Создание подписей, кнопок, подсказок и строк с переключателями. |

## Редактирование выбранного питомца

`src/CatCursor/Editor/`

| Файл | Назначение |
|---|---|
| [EditorPage.cs](../src/CatCursor/Editor/EditorPage.cs) | Вкладки редактора, числовые поля, изменения внешности и пробный запуск анимаций. |
| [IdleOptions.cs](../src/CatCursor/Editor/IdleOptions.cs) | Игрушка и разрешение засыпать для выбранного питомца. |
| [EditorArtwork.cs](../src/CatCursor/Editor/EditorArtwork.cs) | Векторный рисунок клубков и вспомогательные операции с цветами. |
| [EditorColorPalette.cs](../src/CatCursor/Editor/EditorColorPalette.cs) | Образцы цветов и выбор собственного оттенка. |
| [EditorSectionIcons.cs](../src/CatCursor/Editor/EditorSectionIcons.cs) | Рисует иконки вкладок и подбирает цвета выделения по облику питомца и теме окна. |
| [EditorToggle.cs](../src/CatCursor/Editor/EditorToggle.cs) | Переключатель с клубком и нитью. |

## Профиль пользователя

`src/CatCursor/Profiles/`

| Файл | Назначение |
|---|---|
| [PreviewSettings.cs](../src/CatCursor/Profiles/PreviewSettings.cs) | Каталог питомцев, чтение JSON, проверка значений, облики и поведение по идентификатору, запись с заменой файла. |
| [ProfileWriter.cs](../src/CatCursor/Profiles/ProfileWriter.cs) | Последовательная запись последних изменений, повтор после блокировки и ожидание при закрытии. |

## Предпросмотр модели

`src/CatCursor/Preview/`

| Файл | Назначение |
|---|---|
| [PetPreview.cs](../src/CatCursor/Preview/PetPreview.cs) | Управление анимацией, частотой кадров, качеством и ресурсами предпросмотра. |
| [PreviewGestures.cs](../src/CatCursor/Preview/PreviewGestures.cs) | Вращение перетаскиванием, захват указателя, стрелки и Home. |
| [CompositionPetSurface.cs](../src/CatCursor/Preview/CompositionPetSurface.cs) | Вывод кадров Direct3D 12 через Microsoft.UI.Composition под элементами XAML. |
| [PreviewMetrics.cs](../src/CatCursor/Preview/PreviewMetrics.cs) | Необязательный локальный журнал времени кадра и загрузки предпросмотра. |

## Форма окна

`src/CatCursor/Window/`

| Файл | Назначение |
|---|---|
| [AnimalFrame.cs](../src/CatCursor/Window/AnimalFrame.cs) | Подстраивает силуэт, положение и область взаимодействия окна под выбранное животное. |
| [FrameArtworkLayer.cs](../src/CatCursor/Window/FrameArtworkLayer.cs) | Вспомогательное окно, выводящее цвет и сглаженные края украшений. |
| [FrameContours.cs](../src/CatCursor/Window/FrameContours.cs) | Контуры, кривые и преобразования геометрии ушей и хвоста. |
| [FrameNative.cs](../src/CatCursor/Window/FrameNative.cs) | Вызовы Win32 для рамки, области окна и отрисовки. |

## Связь процессов

`src/CatCursor/Ipc/`

| Файл | Назначение |
|---|---|
| [EditorConnection.cs](../src/CatCursor/Ipc/EditorConnection.cs) | Клиент именованного канала. Объединяет частые изменения редактора и передаёт команды. |
| [EditorServer.cs](../src/CatCursor/Ipc/EditorServer.cs) | Сервер канала в фоновом процессе. Следит за подключением и выходом редактора. |

## Питомец на рабочем столе

`src/CatCursor/Desktop/`

| Файл | Назначение |
|---|---|
| [PetHost.cs](../src/CatCursor/Desktop/PetHost.cs) | Один фоновый процесс на профиль, запуск редактора, включение и выгрузка питомца. |
| [PetTray.cs](../src/CatCursor/Desktop/PetTray.cs) | Значок и меню в трее, обработка сообщений Windows. |
| [DesktopPet.cs](../src/CatCursor/Desktop/DesktopPet.cs) | Рабочий поток, обработка ввода, изменение позы, видимости и вывод кадра. |
| [DesktopFramePlanner.cs](../src/CatCursor/Desktop/DesktopFramePlanner.cs) | Решение о перемещении и перерисовке, частоты, адаптивное сглаживание и использование сохранённой позы. |
| [DesktopPetClock.cs](../src/CatCursor/Desktop/DesktopPetClock.cs) | Расписание кадров и ожидание следующего события или срока таймера. |
| [DesktopPetPlacement.cs](../src/CatCursor/Desktop/DesktopPetPlacement.cs) | Размещение модели относительно указателя и краёв монитора с учётом DPI. |
| [CompanionWindow.cs](../src/CatCursor/Desktop/CompanionWindow.cs) | Прозрачное окно, порядок окон, координаты, ввод и управление поверхностью питомца. |
| [OverlayNative.cs](../src/CatCursor/Desktop/OverlayNative.cs) | Типы и функции Win32 для окна питомца. |
| [PointerInput.cs](../src/CatCursor/Desktop/PointerInput.cs) | Определение печати, состояния указателя и условий плавного скрытия. |
| [RestingPose.cs](../src/CatCursor/Desktop/RestingPose.cs) | Сравнение геометрии с предыдущей позой для пропуска малозаметных изменений в покое. |
| [LaserPointer.cs](../src/CatCursor/Desktop/LaserPointer.cs) | Управление режимом лазера и возврат системного курсора. |
| [CursorPlatform.cs](../src/CatCursor/Desktop/CursorPlatform.cs) | Создание изображения лазера, копирование и сравнение системных курсоров. |
| [CursorGuard.cs](../src/CatCursor/Desktop/CursorGuard.cs) | Отдельный процесс, который восстанавливает курсор при неожиданном выходе приложения. |

## Анимация и рендеринг на C#

`src/CatCursor/Engine/`

| Файл | Назначение |
|---|---|
| [Bindings.cs](../src/CatCursor/Engine/Bindings.cs) | Системные типы GDI, доступ к папке профиля и загрузка строк для движка. |
| [Composition12.cs](../src/CatCursor/Engine/Composition12.cs) | Привязка слоёв питомца и эффектов к окну через DirectComposition. |
| [Direct12.cs](../src/CatCursor/Engine/Direct12.cs) | Интерфейс C# к нативной библиотеке, загрузка шейдеров и создание поверхностей. |
| [Effects.cs](../src/CatCursor/Engine/Effects.cs) | Облачка с речью, выбор шрифта, сердечки и другие эффекты. |
| [Follower.cs](../src/CatCursor/Engine/Follower.cs) | Как питомец следует за указателем и реагирует на ввод. |
| [Maths.cs](../src/CatCursor/Engine/Maths.cs) | Векторы, интерполяция, углы и другие вычисления для анимации. |
| [PetRaster.cs](../src/CatCursor/Engine/PetRaster.cs) | Отрисовка позы в растровое изображение для миниатюр и предпросмотра. |
| [Pose.cs](../src/CatCursor/Engine/Pose.cs) | Состояния анимации, позы и переходы между действиями. |
| [PreviewDevice.cs](../src/CatCursor/Engine/PreviewDevice.cs) | Отдельный графический контекст для редактора и проверка готовности к отправке кадра. |
| [Renderer.cs](../src/CatCursor/Engine/Renderer.cs) | Подготовка примитивов модели, области рисования и данных для GPU. |
| [Rig.cs](../src/CatCursor/Engine/Rig.cs) | Преобразование позы и облика в геометрию туловища, конечностей, мордочки и аксессуаров. |
| [RunCache.cs](../src/CatCursor/Engine/RunCache.cs) | Повторное использование кадров бега, размещение в видеопамяти и очистка кеша. |
| [Still.cs](../src/CatCursor/Engine/Still.cs) | Сборка изображения из модели, эффектов, скелета или эмодзи. |
| [Style.cs](../src/CatCursor/Engine/Style.cs) | Встроенные облики, параметры модели, цвета и совместимость со старыми профилями. |
| [Toys.cs](../src/CatCursor/Engine/Toys.cs) | Движение игрушек, их отрисовка и связанные позы. |
| [cat.hlsl](../src/CatCursor/Engine/cat.hlsl) | Шейдеры тела, теней, окраски и сглаживания для рабочего стола и предпросмотра. |

## Нативный модуль Direct3D 12

`src/CatCursor/Native/`

| Файл | Назначение |
|---|---|
| [CatD3D12.cpp](../src/CatCursor/Native/CatD3D12.cpp) | Экспорт функций для C#, конвейер рисования, поверхности, команды и время жизни кадров. |
| [Gpu.h](../src/CatCursor/Native/Gpu.h) | Создание устройства, очередь команд и синхронизация по GPU fence. |
| [Readback.h](../src/CatCursor/Native/Readback.h) | Ожидание готовности результата и копирование строк с GPU в память CPU по запросу. |
| [build.ps1](../src/CatCursor/Native/build.ps1) | Поиск инструментов Visual C++, компиляция и сборка CatD3D12.dll. |

## Ресурсы

`src/CatCursor/Assets/`

| Файл | Назначение |
|---|---|
| [cat.ico](../src/CatCursor/Assets/cat.ico) | Значок приложения и мастера установки. |
| [en.json](../src/CatCursor/Assets/en.json) | Исходные строки движка, включая подписи и реплики. |

## Отдельный установщик и деинсталлятор

`src/Setup/`

| Файл | Назначение |
|---|---|
| [CatCursor.Setup.csproj](../src/Setup/CatCursor.Setup.csproj) | Проект WPF с параметрами сборки установщика, удаления и тестового режима. |
| [app.manifest](../src/Setup/app.manifest) | Права запуска и DPI мастера. |
| [Build.ps1](../src/Setup/Build.ps1) | Публикация приложения, контрольные суммы, необязательная подпись, ZIP и единый EXE. |
| [Verify.ps1](../src/Setup/Verify.ps1) | Сценарий проверки установки, переноса между версиями, отката и удаления через интерфейс. |
| [Program.cs](../src/Setup/Program.cs) | Точка входа мастера и запрет двух одновременных установок. |
| [Wizard.xaml](../src/Setup/Wizard.xaml) | Разметка окна с ушками, хвостом и переключателями. |
| [Wizard.xaml.cs](../src/Setup/Wizard.xaml.cs) | Темы, варианты установки, обработка нажатий, прогресс и сообщения об ошибках. |
| [InstallTarget.cs](../src/Setup/InstallTarget.cs) | Поиск предыдущей версии, выбор каталога и проверка условий операции. |
| [Package.cs](../src/Setup/Package.cs) | Чтение манифестов, распаковка и проверка SHA-256. |
| [Deployment.cs](../src/Setup/Deployment.cs) | Последовательность операций установки, восстановления, переноса и удаления. |
| [FileChanges.cs](../src/Setup/FileChanges.cs) | Проверка путей, резервные копии, откат и очистка опустевших каталогов. |
| [AppSession.cs](../src/Setup/AppSession.cs) | Штатное завершение процессов конкретной установленной копии. |
| [ShellIntegration.cs](../src/Setup/ShellIntegration.cs) | Ярлыки, автозапуск и регистрация в списке установленных приложений. |
| [UninstallerCleanup.cs](../src/Setup/UninstallerCleanup.cs) | Очистка временной копии деинсталлятора после закрытия окна. |

## Тест ProfileCheck

`tests/ProfileCheck/`

| Файл | Назначение |
|---|---|
| [ProfileCheck.csproj](../tests/ProfileCheck/ProfileCheck.csproj) | Сборка теста и подключение проверяемых исходных файлов. |
| [Program.cs](../tests/ProfileCheck/Program.cs) | Чтение прежних настроек, раздельное поведение питомцев, блокировка файла и повтор записи. |

## Тест PlacementCheck

`tests/PlacementCheck/`

| Файл | Назначение |
|---|---|
| [PlacementCheck.csproj](../tests/PlacementCheck/PlacementCheck.csproj) | Сборка теста и подключение проверяемых исходных файлов. |
| [Program.cs](../tests/PlacementCheck/Program.cs) | Планирование кадров, DPI, переход в сон, края экрана и панель задач. |

## Тест TypingEvidenceCheck

`tests/TypingEvidenceCheck/`

| Файл | Назначение |
|---|---|
| [TypingEvidenceCheck.csproj](../tests/TypingEvidenceCheck/TypingEvidenceCheck.csproj) | Сборка теста и подключение проверяемых исходных файлов. |
| [Program.cs](../tests/TypingEvidenceCheck/Program.cs) | Распознавание печати и плавное скрытие питомца. |

## Тест CursorGuardCheck

`tests/CursorGuardCheck/`

| Файл | Назначение |
|---|---|
| [CursorGuardCheck.csproj](../tests/CursorGuardCheck/CursorGuardCheck.csproj) | Сборка теста и подключение проверяемых исходных файлов. |
| [Program.cs](../tests/CursorGuardCheck/Program.cs) | Штатный и аварийный выход с имитацией дескрипторов курсора без изменения указателя Windows. |

## Изображения питомцев

`src/CatCursor/Assets/Pets/`

| Файл | Назначение |
|---|---|
| [midnight.png](../src/CatCursor/Assets/Pets/midnight.png) | Полночь. Изображение 480×440 для статического предпросмотра. |
| [midnight-tile.png](../src/CatCursor/Assets/Pets/midnight-tile.png) | Полночь. Миниатюра 256×256 для галереи. |
| [marmalade.png](../src/CatCursor/Assets/Pets/marmalade.png) | Мармелад. Изображение 480×440 для статического предпросмотра. |
| [marmalade-tile.png](../src/CatCursor/Assets/Pets/marmalade-tile.png) | Мармелад. Миниатюра 256×256 для галереи. |
| [tuxedo.png](../src/CatCursor/Assets/Pets/tuxedo.png) | Смокинг. Изображение 480×440 для статического предпросмотра. Также используется в установщике. |
| [tuxedo-tile.png](../src/CatCursor/Assets/Pets/tuxedo-tile.png) | Смокинг. Миниатюра 256×256 для галереи. |
| [calico.png](../src/CatCursor/Assets/Pets/calico.png) | Трёхцветная. Изображение 480×440 для статического предпросмотра. |
| [calico-tile.png](../src/CatCursor/Assets/Pets/calico-tile.png) | Трёхцветная. Миниатюра 256×256 для галереи. |
| [siamese.png](../src/CatCursor/Assets/Pets/siamese.png) | Сиамская. Изображение 480×440 для статического предпросмотра. |
| [siamese-tile.png](../src/CatCursor/Assets/Pets/siamese-tile.png) | Сиамская. Миниатюра 256×256 для галереи. |
| [smoke.png](../src/CatCursor/Assets/Pets/smoke.png) | Дымок. Изображение 480×440 для статического предпросмотра. |
| [smoke-tile.png](../src/CatCursor/Assets/Pets/smoke-tile.png) | Дымок. Миниатюра 256×256 для галереи. |
| [fox.png](../src/CatCursor/Assets/Pets/fox.png) | Лисёнок. Изображение 480×440 для статического предпросмотра. |
| [fox-tile.png](../src/CatCursor/Assets/Pets/fox-tile.png) | Лисёнок. Миниатюра 256×256 для галереи. |
| [bunny.png](../src/CatCursor/Assets/Pets/bunny.png) | Снежок. Изображение 480×440 для статического предпросмотра. |
| [bunny-tile.png](../src/CatCursor/Assets/Pets/bunny-tile.png) | Снежок. Миниатюра 256×256 для галереи. |
| [bear.png](../src/CatCursor/Assets/Pets/bear.png) | Медвежонок. Изображение 480×440 для статического предпросмотра. |
| [bear-tile.png](../src/CatCursor/Assets/Pets/bear-tile.png) | Медвежонок. Миниатюра 256×256 для галереи. |
| [puppy.png](../src/CatCursor/Assets/Pets/puppy.png) | Щенок. Изображение 480×440 для статического предпросмотра. |
| [puppy-tile.png](../src/CatCursor/Assets/Pets/puppy-tile.png) | Щенок. Миниатюра 256×256 для галереи. |
| [santa.png](../src/CatCursor/Assets/Pets/santa.png) | Санта. Изображение 480×440 для статического предпросмотра. |
| [santa-tile.png](../src/CatCursor/Assets/Pets/santa-tile.png) | Санта. Миниатюра 256×256 для галереи. |
| [frog.png](../src/CatCursor/Assets/Pets/frog.png) | Лягушка. Изображение 480×440 для статического предпросмотра. |
| [frog-tile.png](../src/CatCursor/Assets/Pets/frog-tile.png) | Лягушка. Миниатюра 256×256 для галереи. |
