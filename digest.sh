#!/usr/bin/env bash
set -euo pipefail

CDPATH='' cd -- "$(dirname -- "${BASH_SOURCE[0]}")"

if ! command -v dotnet >/dev/null; then
    printf '%s\n' 'Установите .NET 10 SDK — https://dotnet.microsoft.com/download/dotnet/10.0' >&2
    exit 127
fi

prompt_for_openrouter_key() {
    if [[ -n ${OPENROUTER_API_KEY:+set} ]]; then
        return
    fi

    printf '%s\n' 'Ключ OpenRouter на один запуск. Нажмите Enter, чтобы использовать сохранённый ключ.'
    printf '> '
    if ! IFS= read -rs OPENROUTER_API_KEY; then
        printf '\n'
        exit 1
    fi
    printf '\n'
    export OPENROUTER_API_KEY
}

if (( $# == 0 )); then
    printf '%s\n' \
        'Butcher Hero · Дайджест' \
        '1. Создать демо без ключей' \
        '2. Собрать материалы и создать выпуск через OpenRouter' \
        '3. Обработать очередь с одним повтором при ошибке 429' \
        '4. Собрать страницу из сохранённых выпусков' \
        '5. Показать состояние и настройки' \
        '0. Выйти'
    printf '> '
    IFS= read -r choice || exit 0
    case "$choice" in
        1) set -- demo ;;
        2) set -- run ;;
        3) set -- run --pending-only --retry ;;
        4) set -- render ;;
        5) set -- status ;;
        0) exit 0 ;;
        *)
            printf '%s\n' 'Выберите число от 0 до 5.' >&2
            exit 2
            ;;
    esac

    if [[ $1 == run ]]; then
        prompt_for_openrouter_key
    fi
fi

exec dotnet run --project CLI -p:BuildInParallel=false -- "$@"
