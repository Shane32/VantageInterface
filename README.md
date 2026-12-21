# VantageInterface

Controller commands and connection cleanup use asynchronous APIs. Use the `Async` command methods, such as `Set.LoadAsync` and `Get.LoadAsync`, and dispose controllers and acquired connections with `await using`. Use `await foreach` over `IVConnection.AsyncNotifications` to read protocol lines or subscribe to the typed events on `VControl`.
