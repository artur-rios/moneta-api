using ArturRios.Mediator.Command;
using ArturRios.Mediator.Command.Interfaces;
using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Jobs;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Command.Validation;
using ArturRios.Moneta.Shared.Apps;
using ArturRios.Moneta.Shared.Checkouts;
using ArturRios.Moneta.Shared.Scheduling;
using ArturRios.Moneta.Shared.Sellers;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;

namespace ArturRios.Moneta.Command.Registration;

public static class CommandRegistration
{
    /// <summary>Registers the command mediator, the command handlers and their validators; each use case adds its own.</summary>
    public static IServiceCollection AddCommandHandlers(this IServiceCollection services)
    {
        services.AddScoped<CommandMediator>();

        // FR-AU-01: the sign-in relay.
        services.AddScoped<IValidator<SignInCommand>, SignInCommandValidator>();
        services.AddScoped<ICommandHandlerAsync<SignInCommand, SignInCommandOutput>, SignInCommandHandler>();
        services.AddScoped<IValidator<VerifyTwoFactorCommand>, VerifyTwoFactorCommandValidator>();
        services.AddScoped<ICommandHandlerAsync<VerifyTwoFactorCommand, SignInCommandOutput>, VerifyTwoFactorCommandHandler>();
        services.AddScoped<IValidator<ResendTwoFactorCodeCommand>, ResendTwoFactorCodeCommandValidator>();
        services.AddScoped<ICommandHandlerAsync<ResendTwoFactorCodeCommand, ResendTwoFactorCodeCommandOutput>,
            ResendTwoFactorCodeCommandHandler>();
        services.AddScoped<IValidator<GoogleSignInCommand>, GoogleSignInCommandValidator>();
        services.AddScoped<ICommandHandlerAsync<GoogleSignInCommand, SignInCommandOutput>, GoogleSignInCommandHandler>();

        // FR-AU-15, FR-AU-16: password recovery (UC-45).
        services.AddScoped<IValidator<RequestPasswordRecoveryCommand>, RequestPasswordRecoveryCommandValidator>();
        services.AddScoped<ICommandHandlerAsync<RequestPasswordRecoveryCommand, PasswordCommandOutput>,
            RequestPasswordRecoveryCommandHandler>();
        services.AddScoped<IValidator<ResetPasswordCommand>, ResetPasswordCommandValidator>();
        services.AddScoped<ICommandHandlerAsync<ResetPasswordCommand, PasswordCommandOutput>,
            ResetPasswordCommandHandler>();

        // FR-AU-14: an account from an invitation.
        services.AddScoped<IValidator<CreateInvitationAccountCommand>, CreateInvitationAccountCommandValidator>();
        services.AddScoped<ICommandHandlerAsync<CreateInvitationAccountCommand, SignInCommandOutput>,
            CreateInvitationAccountCommandHandler>();

        // UC-01.
        services.AddScoped<IValidator<InviteSellerCommand>, InviteSellerCommandValidator>();
        services.AddScoped<ICommandHandlerAsync<InviteSellerCommand, SellerInvitationCommandOutput>,
            InviteSellerCommandHandler>();
        services.AddScoped<ICommandHandlerAsync<RevokeSellerInvitationCommand, SellerInvitationCommandOutput>,
            RevokeSellerInvitationCommandHandler>();

        // UC-02.
        services.AddScoped<MemberProfiles>();
        services.AddScoped<IValidator<AcceptSellerInvitationCommand>, AcceptSellerInvitationCommandValidator>();
        services.AddScoped<AcceptMemberInvitation>();
        services.AddScoped<ICommandHandlerAsync<AcceptSellerInvitationCommand, SellerMembershipCommandOutput>,
            AcceptSellerInvitationCommandHandler>();

        // UC-03.
        services.AddScoped<ICommandHandlerAsync<ChangeSellerStateCommand, PlatformSellerCommandOutput>,
            ChangeSellerStateCommandHandler>();

        // UC-04.
        services.AddScoped<SellerAccess>();
        services.AddScoped<IValidator<UpdateSellerSettingsCommand>, UpdateSellerSettingsCommandValidator>();
        services.AddScoped<ICommandHandlerAsync<UpdateSellerSettingsCommand, SellerSettingsCommandOutput>,
            UpdateSellerSettingsCommandHandler>();
        services.AddScoped<IValidator<ChangeMemberRoleCommand>, ChangeMemberRoleCommandValidator>();
        services.AddScoped<ICommandHandlerAsync<ChangeMemberRoleCommand, MemberCommandOutput>,
            ChangeMemberRoleCommandHandler>();
        services.AddScoped<ICommandHandlerAsync<RemoveMemberCommand, MemberCommandOutput>, RemoveMemberCommandHandler>();
        services.AddScoped<ICommandHandlerAsync<LeaveSellerCommand, MemberCommandOutput>, LeaveSellerCommandHandler>();
        services.AddScoped<IValidator<InviteMemberCommand>, InviteMemberCommandValidator>();
        services.AddScoped<ICommandHandlerAsync<InviteMemberCommand, MemberInvitationCommandOutput>,
            InviteMemberCommandHandler>();
        services.AddScoped<ICommandHandlerAsync<RevokeMemberInvitationCommand, MemberInvitationCommandOutput>,
            RevokeMemberInvitationCommandHandler>();

        services.AddScoped<PaymentCredentialCheck>();

        // UC-08.
        services.AddScoped<ICommandHandlerAsync<ConnectPaymentAccountCommand, PaymentAccountCommandOutput>,
            ConnectPaymentAccountCommandHandler>();

        // UC-10.
        services.AddScoped<ICommandHandlerAsync<ReplacePaymentCredentialsCommand, PaymentAccountCommandOutput>,
            ReplacePaymentCredentialsCommandHandler>();
        services.AddScoped<ICommandHandlerAsync<RemovePaymentAccountCommand, PaymentAccountCommandOutput>,
            RemovePaymentAccountCommandHandler>();

        // UC-16.
        services.AddScoped<IValidator<CreateProductCommand>, CreateProductCommandValidator>();
        services.AddScoped<IValidator<UpdateProductCommand>, UpdateProductCommandValidator>();
        services.AddScoped<ICommandHandlerAsync<CreateProductCommand, ProductCommandOutput>,
            CreateProductCommandHandler>();
        services.AddScoped<ICommandHandlerAsync<UpdateProductCommand, ProductCommandOutput>,
            UpdateProductCommandHandler>();
        services.AddScoped<ICommandHandlerAsync<ArchiveProductCommand, ProductCommandOutput>,
            ArchiveProductCommandHandler>();

        // UC-17.
        services.AddScoped<IValidator<CreatePriceCommand>, CreatePriceCommandValidator>();
        services.AddScoped<IValidator<UpdatePriceCommand>, UpdatePriceCommandValidator>();
        services.AddScoped<ICommandHandlerAsync<CreatePriceCommand, PriceCommandOutput>, CreatePriceCommandHandler>();
        services.AddScoped<ICommandHandlerAsync<UpdatePriceCommand, PriceCommandOutput>, UpdatePriceCommandHandler>();
        services.AddScoped<ICommandHandlerAsync<ArchivePriceCommand, PriceCommandOutput>,
            ArchivePriceCommandHandler>();

        // UC-18.
        services.AddScoped<IValidator<CreateCouponCommand>, CreateCouponCommandValidator>();
        services.AddScoped<ICommandHandlerAsync<CreateCouponCommand, CouponCommandOutput>,
            CreateCouponCommandHandler>();
        services.AddScoped<ICommandHandlerAsync<ArchiveCouponCommand, CouponCommandOutput>,
            ArchiveCouponCommandHandler>();

        // UC-13.
        services.AddScoped<IValidator<CreateIntegrationCommand>, CreateIntegrationCommandValidator>();
        services.AddScoped<ICommandHandlerAsync<CreateIntegrationCommand, IntegrationCommandOutput>,
            CreateIntegrationCommandHandler>();
        services.AddScoped<ICommandHandlerAsync<DeleteIntegrationCommand, IntegrationCommandOutput>,
            DeleteIntegrationCommandHandler>();
        services.AddScoped<ICommandHandlerAsync<CreateApiKeyCommand, ApiKeyCommandOutput>,
            CreateApiKeyCommandHandler>();
        services.AddScoped<ICommandHandlerAsync<RevokeApiKeyCommand, ApiKeyCommandOutput>,
            RevokeApiKeyCommandHandler>();

        // UC-14.
        services.AddScoped<IValidator<SetWebhookEndpointCommand>, SetWebhookEndpointCommandValidator>();
        services.AddScoped<ICommandHandlerAsync<SetWebhookEndpointCommand, WebhookEndpointCommandOutput>,
            SetWebhookEndpointCommandHandler>();
        services.AddScoped<ICommandHandlerAsync<ReplaceWebhookSecretCommand, WebhookEndpointCommandOutput>,
            ReplaceWebhookSecretCommandHandler>();
        services.AddScoped<ICommandHandlerAsync<RemoveWebhookEndpointCommand, WebhookEndpointCommandOutput>,
            RemoveWebhookEndpointCommandHandler>();

        // UC-15.
        services.AddScoped<ICommandHandlerAsync<ResendEventCommand, DeliveryCommandOutput>,
            ResendEventCommandHandler>();

        // UC-19.
        services.AddScoped<AppAccess>();
        services.AddScoped<IValidator<OpenCheckoutCommand>, OpenCheckoutCommandValidator>();
        services.AddScoped<ICommandHandlerAsync<OpenCheckoutCommand, CheckoutCommandOutput>,
            OpenCheckoutCommandHandler>();

        // UC-20.
        services.AddScoped<CheckoutPages>();
        services.AddScoped<CheckoutPayments>();
        services.AddScoped<ICommandHandlerAsync<ReceiveNotificationCommand, NotificationCommandOutput>,
            ReceiveNotificationCommandHandler>();
        services.AddScoped<IScheduledJob, SettlePaymentsJob>();
        services.AddScoped<IScheduledJob, RemoveSavedMethodsJob>();
        services.AddScoped<IValidator<SetCheckoutCustomerCommand>, SetCheckoutCustomerCommandValidator>();
        services.AddScoped<ICommandHandlerAsync<SetCheckoutCustomerCommand, CheckoutPageCommandOutput>,
            SetCheckoutCustomerCommandHandler>();
        services.AddScoped<ICommandHandlerAsync<ConfirmCheckoutEmailCommand, CheckoutPageCommandOutput>,
            ConfirmCheckoutEmailCommandHandler>();
        services.AddScoped<ICommandHandlerAsync<ApplyCheckoutCouponCommand, CheckoutPageCommandOutput>,
            ApplyCheckoutCouponCommandHandler>();
        services.AddScoped<ICommandHandlerAsync<RemoveCheckoutCouponCommand, CheckoutPageCommandOutput>,
            RemoveCheckoutCouponCommandHandler>();
        services.AddScoped<ICommandHandlerAsync<PrepareCardEntryCommand, CheckoutPageCommandOutput>,
            PrepareCardEntryCommandHandler>();
        services.AddScoped<ICommandHandlerAsync<PayCheckoutCommand, CheckoutPageCommandOutput>,
            PayCheckoutCommandHandler>();
        services.AddScoped<ICommandHandlerAsync<RefreshCheckoutCommand, CheckoutPageCommandOutput>,
            RefreshCheckoutCommandHandler>();

        // UC-25.
        services.AddScoped<CheckoutEndings>();
        services.AddScoped<IScheduledJob, ExpireCheckoutsJob>();
        services.AddScoped<ICommandHandlerAsync<CancelCheckoutCommand, CheckoutCommandOutput>,
            CancelCheckoutCommandHandler>();

        // UC-26.
        services.AddScoped<Renewals>();
        services.AddScoped<IScheduledJob, RenewSubscriptionsJob>();

        // UC-40: the App API creates customers.
        services.AddScoped<IValidator<CreateAppCustomerCommand>, CreateAppCustomerCommandValidator>();
        services.AddScoped<ICommandHandlerAsync<CreateAppCustomerCommand, AppCustomerCommandOutput>,
            CreateAppCustomerCommandHandler>();

        // UC-41.
        services.AddScoped<ICommandHandlerAsync<EraseSellerCustomerCommand, ErasedCustomerCommandOutput>,
            EraseSellerCustomerCommandHandler>();

        // UC-37.
        services.AddScoped<IValidator<CreateSessionLinkCommand>, CreateSessionLinkCommandValidator>();
        services.AddScoped<ICommandHandlerAsync<CreateSessionLinkCommand, SessionLinkCommandOutput>,
            CreateSessionLinkCommandHandler>();
        services.AddScoped<ICommandHandlerAsync<OpenCustomerSessionCommand, CustomerSessionCommandOutput>,
            OpenCustomerSessionCommandHandler>();

        // UC-28.
        services.AddScoped<SubscriptionChanges>();
        services.AddScoped<ICommandHandlerAsync<ChangeCustomerSubscriptionCommand, SubscriptionChangeCommandOutput>,
            ChangeCustomerSubscriptionCommandHandler>();
        services.AddScoped<ICommandHandlerAsync<ChangeAppSubscriptionCommand, SubscriptionChangeCommandOutput>,
            ChangeAppSubscriptionCommandHandler>();
        services.AddScoped<ICommandHandlerAsync<SetAppSubscriptionCouponCommand, SubscriptionChangeCommandOutput>,
            SetAppSubscriptionCouponCommandHandler>();
        services.AddScoped<ICommandHandlerAsync<RemoveAppSubscriptionCouponCommand, SubscriptionChangeCommandOutput>,
            RemoveAppSubscriptionCouponCommandHandler>();
        services.AddScoped<ICommandHandlerAsync<ChangeSellerSubscriptionCommand, SubscriptionChangeCommandOutput>,
            ChangeSellerSubscriptionCommandHandler>();

        // UC-30.
        services.AddScoped<BillPayments>();
        services.AddScoped<ICommandHandlerAsync<PrepareBillCardEntryCommand, BillPageCommandOutput>,
            PrepareBillCardEntryCommandHandler>();
        services.AddScoped<ICommandHandlerAsync<PayBillCommand, BillPageCommandOutput>, PayBillCommandHandler>();
        services.AddScoped<ICommandHandlerAsync<RefreshBillCommand, BillPageCommandOutput>, RefreshBillCommandHandler>();
        services.AddScoped<ICommandHandlerAsync<PayCustomerBillCommand, BillPageCommandOutput>,
            PayCustomerBillCommandHandler>();

        // UC-31.
        services.AddScoped<MethodSetups>();
        // UC-32.
        services.AddScoped<MethodRemovals>();

        // UC-34: refunds, by a member, by Moneta for late payments (FR-CK-30), and settled by the companies' events.
        services.AddScoped<Refunds>();
        services.AddScoped<ICommandHandlerAsync<RefundPaymentCommand, RefundCommandOutput>,
            RefundPaymentCommandHandler>();
        services.AddScoped<IScheduledJob, SettleRefundsJob>();

        // UC-33: a customer's refund within 7 days.
        services.AddScoped<ICommandHandlerAsync<RequestCustomerRefundCommand, RefundCommandOutput>,
            RequestCustomerRefundCommandHandler>();

        // UC-35: disputes, recorded and closed by the companies' events.
        services.AddScoped<Disputes>();

        // UC-36: a receipt for every paid bill.
        services.AddScoped<Receipts>();
        services.AddScoped<IScheduledJob, IssueReceiptsJob>();
        services.AddScoped<MethodUpdates>();
        services.AddScoped<ICommandHandlerAsync<RemovePaymentMethodCommand, RemovedMethodCommandOutput>,
            RemovePaymentMethodCommandHandler>();
        services.AddScoped<ICommandHandlerAsync<StartMethodSetupCommand, MethodSetupCommandOutput>,
            StartMethodSetupCommandHandler>();
        services.AddScoped<ICommandHandlerAsync<PrepareSetupCardEntryCommand, MethodSetupCommandOutput>,
            PrepareSetupCardEntryCommandHandler>();
        services.AddScoped<ICommandHandlerAsync<SaveCardCommand, MethodSetupCommandOutput>, SaveCardCommandHandler>();
        services.AddScoped<ICommandHandlerAsync<RefreshMethodSetupCommand, MethodSetupCommandOutput>,
            RefreshMethodSetupCommandHandler>();
        services.AddScoped<ICommandHandlerAsync<ChooseSubscriptionMethodsCommand, SubscriptionMethodsCommandOutput>,
            ChooseSubscriptionMethodsCommandHandler>();

        // UC-29.
        services.AddScoped<SubscriptionCancellations>();
        services.AddScoped<SubscriptionHistory>();
        services.AddScoped<ICommandHandlerAsync<CancelCustomerSubscriptionCommand, SubscriptionChangeCommandOutput>,
            CancelCustomerSubscriptionCommandHandler>();
        services.AddScoped<ICommandHandlerAsync<UncancelCustomerSubscriptionCommand, SubscriptionChangeCommandOutput>,
            UncancelCustomerSubscriptionCommandHandler>();
        services.AddScoped<ICommandHandlerAsync<CancelAppSubscriptionCommand, SubscriptionChangeCommandOutput>,
            CancelAppSubscriptionCommandHandler>();
        services.AddScoped<ICommandHandlerAsync<UncancelAppSubscriptionCommand, SubscriptionChangeCommandOutput>,
            UncancelAppSubscriptionCommandHandler>();
        services.AddScoped<ICommandHandlerAsync<CancelSellerSubscriptionCommand, SubscriptionChangeCommandOutput>,
            CancelSellerSubscriptionCommandHandler>();
        services.AddScoped<ICommandHandlerAsync<UncancelSellerSubscriptionCommand, SubscriptionChangeCommandOutput>,
            UncancelSellerSubscriptionCommandHandler>();

        // UC-39.
        services.AddScoped<IValidator<UpdateCustomerDetailsCommand>, UpdateCustomerDetailsCommandValidator>();
        services.AddScoped<ICommandHandlerAsync<UpdateCustomerDetailsCommand, CustomerDetailsCommandOutput>,
            UpdateCustomerDetailsCommandHandler>();
        services.AddScoped<ICommandHandlerAsync<EndCustomerSessionCommand, EndCustomerSessionCommandOutput>,
            EndCustomerSessionCommandHandler>();

        // UC-38.
        services.AddScoped<IValidator<RequestSessionLinkCommand>, RequestSessionLinkCommandValidator>();
        services.AddScoped<ICommandHandlerAsync<RequestSessionLinkCommand, SessionLinkCommandOutput>,
            RequestSessionLinkCommandHandler>();

        // UC-09.
        services.AddScoped<ICommandHandlerAsync<ChangePaymentOrdersCommand, PaymentOrdersCommandOutput>,
            ChangePaymentOrdersCommandHandler>();

        // UC-11.
        services.AddScoped<IValidator<TurnManualPixOnCommand>, TurnManualPixOnCommandValidator>();
        services.AddScoped<ICommandHandlerAsync<TurnManualPixOnCommand, ManualPixCommandOutput>,
            TurnManualPixOnCommandHandler>();
        services.AddScoped<ICommandHandlerAsync<TurnManualPixOffCommand, ManualPixCommandOutput>,
            TurnManualPixOffCommandHandler>();

        // UC-24.
        services.AddScoped<ManualPixPayments>();
        services.AddScoped<ICommandHandlerAsync<ConfirmManualPixPaymentCommand, ManualPixPaymentCommandOutput>,
            ConfirmManualPixPaymentCommandHandler>();
        services.AddScoped<ICommandHandlerAsync<RejectManualPixPaymentCommand, ManualPixPaymentCommandOutput>,
            RejectManualPixPaymentCommandHandler>();

        return services;
    }
}
