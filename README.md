# Sardanapal Core - A Reliable Framework for Fast Business Solutions

## Overview

Welcome to **Sardanapal Core**, a comprehensive framework designed to empower businesses with reliable and efficient software solutions. Our goal is to streamline the development process, enabling you to launch your projects quickly and effectively. With a unique request-response protocol, reusable static functions, and a strong service abstraction layer, Sardanapal Core is your go-to solution for modern business applications.

## Features

- **Fast Start-Up**: Quickly configure your projects with minimal setup time.
  
- **Unique Request-Response Protocol**: Efficiently handle communications between services with our optimized protocol.

- **Reusable Static Functions**: Access a library of static methods that simplify common tasks across different modules.

- **Service Abstraction**: Interact seamlessly with external services while maintaining clean and maintainable code.

## Unique Request-Response Protocol

Our innovative request-response protocol is designed for speed and reliability. It utilizes a lightweight structure that minimizes overhead while ensuring robust communication between components. Key aspects include:

- **Two Datagram Communication**: Reduces the number of messages exchanged, enhancing performance.

- **Resilience**: Built-in mechanisms to handle message loss and delays, ensuring consistent application behavior.

### Example Protocol Structure
```
interface IResponse<TData>
{
  TData Data;
  byte statusCode;
  byte operationType;
  string[] developerMessages;
  string userMessages;
}
```
## Reusable Static Functions

**Sardanapal Core** includes a set of static functions that can be reused across your projects, improving efficiency and reducing redundancy. Examples include:

- **Data Validation**: Simplify input validation processes.
- **Service Management**: Centralize service-related operations.
 
## Service Abstraction

Our service abstraction layer allows you to easily integrate with various APIs without tightly coupling your code to specific implementations. This enhances maintainability and scalability.
### CrudServiceBase and ServicePanelBase are the best examples
## Entity state machines

Use `StateMachineHandlerBase<TEntity, TState>` from `Sardanapal.Domain.StateMachine` with an enum for the entity's states. A derived handler defines the allowed source and destination pairs, supplies any guards, and delegates state reads and writes to the entity. Represent an entity that has yet to be initialized with a nullable state. Define its initial states and the condition for each in an entity getter or method.

For an invoice, `Draft` is eligible for ordinary creation. The [Invoice fixture](Tests/Sardanapal.Domain.Tests/Unit/StateMachineHandlerTests.cs) also allows `ImportedDraft` when its import condition passes. `GetAvailableInitialStatesAsync` lists those choices. `InitializeAsync` uses the sole eligible state when the caller omits a choice. If several are eligible, the caller passes the desired state. The handler checks eligibility again at initialization.

`GetAvailableStatesAsync` lists the next states allowed by the current state and guards. In the example, a draft with at least one line item can move to `Finalized`, and the invoice rejects edits from then on. Both availability queries are read-only. `InitializeAsync` and `TransitionAsync` return a `TransitionStatus` indicating whether the requested change was applied or why it was rejected.

The calling application opens a transaction before loading the invoice and commits after saving. Both operations run `BeforeTransitionAsync` before assigning the state and `AfterTransitionAsync` after assigning it in memory. Initialization has no source state. Keep related writes inside the same transaction and publish external notifications after commit. If a hook or save fails, roll back and discard or reload the invoice instance. The [SQLite tests](Tests/Sardanapal.Ef.Tests/Integration/StateMachineTransactionTests.cs) show the caller's transaction and concurrency checks.

The calling service can subscribe to `BeforeTransition` and `AfterTransition` on the handler instance it uses. Each event runs after the corresponding virtual hook and awaits subscribers in subscription order. Both events carry the transition context and cancellation token. They run for initialization and later transitions, and subscriber failures propagate to the caller so the transaction can roll back. Unsubscribe when the handler outlives the subscribing service.

### EF CRUD and panel services

Register your concrete handler with dependency injection and inject `IStateMachineHandler<TEntity, TState>` into the service. The interface exposes state queries, initialization, transitions, edit checks, and both transition events.

```csharp
services.AddScoped<IStateMachineHandler<Invoice, InvoiceState>, InvoiceHandler>();
```

Implement `IStatableEntity<TState>` on the entity and derive your service from `EFStatableCrudServiceBase` or `EFStatablePanelServiceBase`. The bases keep the existing CRUD and panel interfaces and accept the entity's state machine in their constructor. Override `CanEditAsync` on the state machine to allow edits in the intended states. The services check that policy before mapping an edit and preserve the stored state through the mapping. An entity can implement the interface setter explicitly to keep its public state setter private.

Use `Add(model, ct)` to let the handler select the sole eligible initial state. If several states qualify, `Add` throws `InitialStateSelectionRequiredException<TState>` with the eligible states. Pass the caller's choice to `Add(model, initialState, ct)`. Both overloads use the handler's `GetInitialStates` rules through `InitializeAsync`. An ineligible choice returns a failed response. The service initializes and saves the entity in one transaction. If the caller already opened a transaction, the caller remains responsible for committing or rolling it back.

## Installation
To get started with **Sardanapal Core**, follow these steps:
1. Ask for the public token (arsalan.hadidi1379@gmail.com)
2. Add the nuget profile using the package and url Given in the email response
3. install the provided nuget packages accordingly

### Thanks for your attention
