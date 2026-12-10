# Сборка сайта документации

Страницы сайта находятся в `website/docs`, настройки — в `zensical.toml`. Сайт собирается Zensical и публикуется на GitHub Pages по адресу [andrei-karpov.github.io/VanBaz](https://andrei-karpov.github.io/VanBaz/).

Этот раздел предназначен для сопровождения документации. Для использования ВанБаз Python и Zensical не нужны.

## Локальная сборка

Используйте Python 3.12 и зависимости из `requirements-docs.txt`. В PowerShell из корня репозитория:

```powershell
python -m venv .venv-docs
.\.venv-docs\Scripts\python.exe -m pip install -r requirements-docs.txt
.\.venv-docs\Scripts\python.exe tools/docs.py build
```

Готовый сайт появится в `website/site`. При сборке проверяются внутренние ссылки и изображения. В Git храните исходные страницы и иллюстрации; каталог сборки исключён через `.gitignore`.

## Просмотр

```powershell
.\.venv-docs\Scripts\python.exe tools/docs.py preview
```

Команда соберёт сайт и выберет свободный локальный порт из диапазона 49152–65535. Фактический адрес с префиксом `/VanBaz/` появится в консоли. Завершение — **Ctrl+C**.

## GitHub Pages

В репозитории выберите **Settings → Pages → Source → GitHub Actions**. Workflow `Documentation` собирает сайт при изменении его исходников и конфигурации. В pull request выполняется сборка, а публикация запускается для `main` или вручную через **Actions → Documentation → Run workflow**.

Зависимость Zensical закреплена в `requirements-docs.txt`. Навигация задаётся в `zensical.toml`; новую страницу добавляйте и в соответствующий раздел меню. После изменения адреса сайта обновите `site_url`.

Порядок настройки описан также в [документации Zensical](https://zensical.org/docs/publish-your-site/). Файлы дистрибутива ВанБаз и содержимое пользовательского `Data` в сайт не входят.
