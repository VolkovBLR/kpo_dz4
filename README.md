# ВышМаркет

Два микросервиса маркетплейса и шлюз. Пользователь заводит один счёт, пополняет его и создаёт заказ. Оплата заказа уходит асинхронно: заказ сразу получает статус `NEW`, затем становится `FINISHED` или `CANCELLED`. Склад в этом релизе не учитывается.

Пользователь во всех запросах задаётся заголовком `X-User-Id` (GUID).

## Запуск

```bash
docker compose up --build
```

| Сервис | Адрес |
| --- | --- |
| API Gateway | http://localhost:8080 |
| Orders, Swagger | http://localhost:8081/swagger |
| Payments, Swagger | http://localhost:8082/swagger |
| RabbitMQ Management | http://localhost:15672 (`vysh` / `vysh`) |

Коллекция запросов: `postman/VyshMarket.postman_collection.json`. Её нужно слать в шлюз (`http://localhost:8080`).

Сценарий в коллекции:

1. `POST /api/payments/accounts` — создать счёт.
2. `POST /api/payments/accounts/topup` — пополнить, тело `{ "amount": 500.50 }`.
3. `GET /api/payments/accounts/balance`.
4. `POST /api/orders` — тело `{ "amount": 120.00, "description": "Толстовка Вышки" }`. Ответ `202`, статус `NEW`.
5. Через секунду `GET /api/orders/{id}` — статус `FINISHED`, баланс уменьшен на сумму заказа.
6. Заказ на сумму больше баланса завершается статусом `CANCELLED`, деньги не списываются.

Повторный `POST /api/payments/accounts` для того же пользователя возвращает `409`: счёт один.

Очистить данные: `docker compose down -v`.

Тесты бизнес-логики без брокера:

```bash
dotnet test
```

## Сценарий создания заказа

```mermaid
sequenceDiagram
    participant User
    participant Gateway
    participant Orders
    participant Broker as RabbitMQ
    participant Payments

    User->>Gateway: POST /api/orders
    Gateway->>Orders: создать заказ
    Orders->>Orders: TX: заказ NEW + outbox
    Orders-->>User: 202 NEW
    Orders->>Broker: order.payment.requested
    Broker->>Payments: доставка at-least-once
    Payments->>Payments: TX: inbox + решение + списание + outbox
    Payments->>Broker: order.payment.completed
    Broker->>Orders: результат
    Orders->>Orders: NEW → FINISHED или CANCELLED
```

Синхронные операции — создание счёта, пополнение и чтение баланса — выполняет только Payments. Orders их не вызывает.

## Как держится отказ брокера

Доставка RabbitMQ — **at-least-once**. Сообщения persistent, очереди durable, публикация с publisher confirms. Потребитель подтверждает сообщение только после commit транзакции. Если процесс падает раньше, брокер присылает сообщение снова.

**Exactly-once** здесь не свойство брокера, а свойство обработки.

- **Transactional Outbox в Orders.** Заказ и сообщение `order.payment.requested` пишутся одним `SaveChanges`. Фоновый диспетчер публикует запись и только потом проставляет `PublishedAt`. Повторная публикация того же `messageId` безопасна.
- **Transactional Inbox и Outbox в Payments.** В одной транзакции сервис вставляет `messageId` во входящие, фиксирует решение по `orderId`, меняет баланс, пишет проводку и исходящий результат. Повтор того же сообщения упирается в уникальный ключ и не списывает деньги второй раз. Отдельный уникальный ключ решения по заказу закрывает и случай другого `messageId` на тот же заказ.
- **Идемпотентный статус заказа.** Orders не ведёт inbox: перевод `NEW → FINISHED/CANCELLED` делается условным обновлением. Повторный результат не меняет уже закрытый заказ и не возвращает его в `NEW`.

## Параллельный баланс

Баланс хранится в копейках (`long`). Поле `BalanceCents` — concurrency token: обновление — это compare-and-swap `WHERE BalanceCents = ожидаемое`. Если параллельное пополнение или списание успело раньше, операция перечитывает строку и повторяет попытку. Проводка в `ledger_entries` пишется в той же транзакции, сумма проводок совпадает с балансом. У списания уникальный `orderId`, поэтому одно и то же заказное списание нельзя записать дважды.

Нехватка денег и отсутствие счёта не меняют баланс и дают `CANCELLED` с причиной `InsufficientFunds` или `AccountNotFound`.
