using Sardanapal.Domain.StateMachine;
using Xunit;

namespace Sardanapal.Domain.Tests.Unit
{
    public class StateMachineHandlerTests
    {
        [Fact]
        public async Task InitializesToSoleEligibleStateAndRunsHooksWithNoSource()
        {
            Invoice invoice = new();
            InvoiceHandler handler = new();

            Assert.Equal([InvoiceState.Draft], await handler.GetAvailableInitialStatesAsync(invoice));
            Assert.Empty(await handler.GetAvailableStatesAsync(invoice));
            Assert.Equal(TransitionStatus.NotInitialized, (await handler.TransitionAsync(invoice, InvoiceState.Finalized)).Status);
            Assert.Empty(handler.Calls);

            Assert.Equal(TransitionStatus.Applied, (await handler.InitializeAsync(invoice)).Status);
            Assert.Equal(InvoiceState.Draft, invoice.State);
            Assert.Equal(new HookCall("Before", null, InvoiceState.Draft, null), handler.Calls[0]);
            Assert.Equal(new HookCall("After", null, InvoiceState.Draft, InvoiceState.Draft), handler.Calls[1]);
            Assert.Empty(await handler.GetAvailableInitialStatesAsync(invoice));
            Assert.Equal(TransitionStatus.AlreadyInitialized, (await handler.InitializeAsync(invoice)).Status);
            Assert.Equal(2, handler.Calls.Count);
        }

        [Fact]
        public async Task DeletionIsAllowedByDefaultAndHonorsCancellation()
        {
            IStateMachineHandler<Invoice, InvoiceState> handler = new InvoiceHandler();
            Invoice invoice = new();
            Assert.True(await handler.CanDeleteAsync(invoice));
            using CancellationTokenSource cancellation = new();
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await handler.CanDeleteAsync(invoice, cancellation.Token));
        }

        [Fact]
        public async Task MultipleInitialStatesRequireAnEligibleSelection()
        {
            Invoice invoice = new() { CanImport = true };
            InvoiceHandler handler = new();

            TransitionResult<InvoiceState> missing = await handler.InitializeAsync(invoice);
            Assert.Equal(TransitionStatus.InitialStateSelectionRequired, missing.Status);
            Assert.Equal([InvoiceState.Draft, InvoiceState.ImportedDraft], missing.EligibleInitialStates);

            invoice.CanImport = false;
            TransitionResult<InvoiceState> stale = await handler.InitializeAsync(invoice, InvoiceState.ImportedDraft);
            Assert.Equal(TransitionStatus.InitialStateNotEligible, stale.Status);
            Assert.Equal([InvoiceState.Draft], stale.EligibleInitialStates);
            Assert.Null(invoice.State);
            Assert.Empty(handler.Calls);

            invoice.CanImport = true;
            Assert.Equal(TransitionStatus.Applied, (await handler.InitializeAsync(invoice, InvoiceState.ImportedDraft)).Status);
            Assert.Equal(InvoiceState.ImportedDraft, invoice.State);
        }

        [Fact]
        public async Task NoEligibleInitialStateLeavesTheEntityUninitialized()
        {
            Invoice invoice = new() { CanStartDraft = false };
            InvoiceHandler handler = new();

            Assert.Empty(await handler.GetAvailableInitialStatesAsync(invoice));
            Assert.Equal(TransitionStatus.NoEligibleInitialState, (await handler.InitializeAsync(invoice)).Status);
            Assert.Null(invoice.State);
            Assert.Empty(handler.Calls);
        }

        [Fact]
        public async Task FinalizationRechecksTheGuardAndLocksEdits()
        {
            Invoice invoice = new();
            InvoiceHandler handler = new();
            await handler.InitializeAsync(invoice);
            handler.Calls.Clear();

            invoice.SetLineCount(1);
            Assert.Equal([InvoiceState.Finalized], await handler.GetAvailableStatesAsync(invoice));
            invoice.SetLineCount(0);
            Assert.Empty(await handler.GetAvailableStatesAsync(invoice));
            Assert.Equal(TransitionStatus.GuardRejected, (await handler.TransitionAsync(invoice, InvoiceState.Finalized)).Status);
            Assert.Equal(InvoiceState.Draft, invoice.State);
            Assert.Empty(handler.Calls);

            invoice.SetLineCount(1);
            Assert.Equal(TransitionStatus.Applied, (await handler.TransitionAsync(invoice, InvoiceState.Finalized)).Status);
            Assert.Equal(new HookCall("Before", InvoiceState.Draft, InvoiceState.Finalized, InvoiceState.Draft), handler.Calls[0]);
            Assert.Equal(new HookCall("After", InvoiceState.Draft, InvoiceState.Finalized, InvoiceState.Finalized), handler.Calls[1]);
            Assert.Empty(await handler.GetAvailableStatesAsync(invoice));
            Assert.Equal(TransitionStatus.TransitionNotDefined, (await handler.TransitionAsync(invoice, InvoiceState.Draft)).Status);
            Assert.Throws<InvalidOperationException>(() => invoice.SetLineCount(2));
            Assert.Equal(2, handler.Calls.Count);
        }

        [Fact]
        public async Task BeforeHookFailureOrCancellationStopsTheStateChange()
        {
            Invoice invoice = new();
            InvoiceHandler handler = new();
            using CancellationTokenSource cancellation = new();
            handler.OnBefore = () => throw new InvalidOperationException("Hook failed");

            await Assert.ThrowsAsync<InvalidOperationException>(async () => await handler.InitializeAsync(invoice));
            Assert.Null(invoice.State);
            Assert.Equal("Before", Assert.Single(handler.Calls).Hook);

            handler.Calls.Clear();
            handler.OnBefore = cancellation.Cancel;
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
                await handler.InitializeAsync(invoice, cancellationToken: cancellation.Token));
            Assert.Null(invoice.State);
            Assert.Equal("Before", Assert.Single(handler.Calls).Hook);
        }

        [Fact]
        public async Task TransitionEventsAwaitSubscribersInOrderAndSkipRejectedTransitions()
        {
            Invoice invoice = new();
            IStateMachineHandler<Invoice, InvoiceState> handler = new InvoiceHandler();
            using CancellationTokenSource cancellation = new();
            List<HookCall> calls = [];

            StateTransitionEventHandler<Invoice, InvoiceState> first = async (context, token) =>
            {
                await Task.Yield();
                Assert.Equal(cancellation.Token, token);
                Assert.Same(invoice, context.Entity);
                calls.Add(new("First", context.From, context.To, invoice.State));
            };
            handler.BeforeTransition += first;
            handler.BeforeTransition += (context, _) =>
            {
                calls.Add(new("Second", context.From, context.To, invoice.State));
                return ValueTask.CompletedTask;
            };
            handler.AfterTransition += (context, _) =>
            {
                calls.Add(new("After", context.From, context.To, invoice.State));
                return ValueTask.CompletedTask;
            };

            await handler.GetAvailableInitialStatesAsync(invoice);
            Assert.Empty(calls);
            await handler.InitializeAsync(invoice, cancellationToken: cancellation.Token);
            Assert.Equal([
                new HookCall("First", null, InvoiceState.Draft, null),
                new HookCall("Second", null, InvoiceState.Draft, null),
                new HookCall("After", null, InvoiceState.Draft, InvoiceState.Draft)
            ], calls);

            calls.Clear();
            handler.BeforeTransition -= first;
            Assert.Equal(TransitionStatus.GuardRejected, (await handler.TransitionAsync(invoice, InvoiceState.Finalized)).Status);
            Assert.Empty(calls);
            invoice.SetLineCount(1);
            await handler.TransitionAsync(invoice, InvoiceState.Finalized);
            Assert.Equal([
                new HookCall("Second", InvoiceState.Draft, InvoiceState.Finalized, InvoiceState.Draft),
                new HookCall("After", InvoiceState.Draft, InvoiceState.Finalized, InvoiceState.Finalized)
            ], calls);
        }

        private enum InvoiceState
        {
            Draft,
            ImportedDraft,
            Finalized
        }

        private sealed class Invoice
        {
            public InvoiceState? State { get; private set; }
            public int LineCount { get; private set; }
            public bool CanStartDraft { get; init; } = true;
            public bool CanImport { get; set; }

            public IEnumerable<InitialState<Invoice, InvoiceState>> GetInitialStates()
            {
                yield return new(InvoiceState.Draft, (invoice, _) => ValueTask.FromResult(invoice.CanStartDraft));
                yield return new(InvoiceState.ImportedDraft, (invoice, _) => ValueTask.FromResult(invoice.CanImport));
            }

            public void ApplyState(InvoiceState state)
            {
                State = state;
            }

            public void SetLineCount(int lineCount)
            {
                if (State == InvoiceState.Finalized)
                {
                    throw new InvalidOperationException("A finalized invoice cannot be edited.");
                }

                LineCount = lineCount;
            }
        }

        private sealed record HookCall(string Hook, InvoiceState? From, InvoiceState To, InvoiceState? ObservedState);

        private sealed class InvoiceHandler : StateMachineHandlerBase<Invoice, InvoiceState>
        {
            public InvoiceHandler() : base([
                new(InvoiceState.Draft, InvoiceState.Finalized, (invoice, _) => ValueTask.FromResult(invoice.LineCount > 0)),
                new(InvoiceState.ImportedDraft, InvoiceState.Finalized, (invoice, _) => ValueTask.FromResult(invoice.LineCount > 0))])
            {
            }

            public List<HookCall> Calls { get; } = [];
            public Action? OnBefore { get; set; }

            protected override InvoiceState? GetState(Invoice entity)
            {
                return entity.State;
            }

            protected override IEnumerable<InitialState<Invoice, InvoiceState>> GetInitialStates(Invoice entity)
            {
                return entity.GetInitialStates();
            }

            protected override void SetState(Invoice entity, InvoiceState state)
            {
                entity.ApplyState(state);
            }

            protected override ValueTask BeforeTransitionAsync(TransitionContext<Invoice, InvoiceState> context, CancellationToken cancellationToken)
            {
                Calls.Add(new("Before", context.From, context.To, context.Entity.State));
                OnBefore?.Invoke();
                return base.BeforeTransitionAsync(context, cancellationToken);
            }

            protected override ValueTask AfterTransitionAsync(TransitionContext<Invoice, InvoiceState> context, CancellationToken cancellationToken)
            {
                Calls.Add(new("After", context.From, context.To, context.Entity.State));
                return base.AfterTransitionAsync(context, cancellationToken);
            }
        }
    }
}
