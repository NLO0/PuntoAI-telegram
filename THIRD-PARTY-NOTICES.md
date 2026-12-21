# Third-party notices

## Word lists (`src/PuntoAI.Core/Data/ru.txt.gz`, `en.txt.gz`)

Lists of frequent Russian and English words used by the layout detector.
They are derived from the **FrequencyWords** project by Hermit Dave
(<https://github.com/hermitdave/FrequencyWords>, 2018 lists), which is built from
the OpenSubtitles corpus (<https://www.opensubtitles.org>).

Modifications: only words made of Russian letters (а–яё) or Latin letters/apostrophe were kept,
words with fewer than 20 occurrences were dropped, counts were removed, the order (by frequency) was preserved.

License of the data: **CC BY-SA 4.0** — <https://creativecommons.org/licenses/by-sa/4.0/>.
The source code of PuntoAI is licensed separately under the MIT license (see `LICENSE`).

## LanguageTool

Онлайн-проверка использует HTTP API проекта LanguageTool (https://languagetool.org) — публичный сервис либо ваш собственный сервер. Код LanguageTool в программу не входит; по условиям публичного API при показе результатов нужна ссылка на languagetool.org (она есть в окне подтверждения и в README).

## Яндекс Спеллер

Онлайн-проверка может использовать HTTP API сервиса «Яндекс Спеллер» (https://yandex.ru/dev/speller/). Код сервиса в программу не входит; использование регулируется условиями https://yandex.ru/legal/speller_api. Название сервиса показывается в окне подтверждения.
