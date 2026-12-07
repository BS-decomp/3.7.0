# shared/ — код, который обязан быть одинаковым на сервере и клиенте

## Что здесь

`MoveSim.cs` — мотор движения игрока, перенесённый 1:1 из клиентского
`client/Assets/Scripts/Assembly-CSharp/vp_FPController.cs`. Только математика:
тяга, гравитация, прыжок, лестница, скорости. Коллизия сюда не входит — она
подключается через `ICollisionWorld`, реализации пишут сервер (BVH) и клиент
(CharacterController).

Файл без `UnityEngine`, без аллокаций в `Step`, на `struct`/`in`-параметрах.

## Как он попадает в обе сборки

| Где | Как |
|---|---|
| сервер | `server/VlalStrike.Server.csproj`: `<Compile Include="..\shared\MoveSim.cs" Link="MoveSim.cs" />` — файл компилируется как есть, копии нет |
| клиент | побайтовая копия `client/Assets/Scripts/Shared/MoveSim.cs`, которую компилирует Unity вместе с `Assembly-CSharp` |
| тесты | через ссылку на серверный проект (`VlalStrike.Shared.MoveSim`) |

## Правила

1. Правится **только** `shared/MoveSim.cs`.
2. После правки: `sh tools/sync-shared.sh --write` (в репозитории `/storage`
   смонтирован noexec, поэтому через `sh`, а не `./`).
3. Проверка: `sh tools/sync-shared.sh` — печатает sha256 и падает с кодом 1,
   если копии разошлись. То же самое проверяет тест
   `shared: client copy of MoveSim.cs is byte-identical to shared/`, так что
   `dotnet run` в `server.tests` не даст закоммитить расхождение.
4. `MoveSim.cs.meta` и `Shared.meta` лежат только в клиенте — скрипт их не трогает.
5. Любая константа — с комментарием `file:line` клиента. Если код клиента и
   отчёт расходятся, прав клиент: сначала перечитать строку, потом менять.

## Что прогнать

```sh
sh tools/sync-shared.sh          # копии совпадают
dotnet build server.tests -c Release
cd server.tests && dotnet run -c Release
```

Должно быть `0 failed, 38 passed`. Тесты движения проверяют числа (скорости по
оружию, высоту и время прыжка, отсутствие баннихопа, лестницу), а не факт вызова.

## Что ещё не сделано

`Room.ApplyMovement` и `NetPlayers` пока живут на своих формулах: `MoveSim`
только скомпилирован в обе сборки. Интеграция — следующая фаза (P1.3), вместе с
`ICollisionWorld` поверх `server/Collision.cs` и `CharacterController` на клиенте.
