using ArturRios.Mediator.Query;
using ArturRios.Mediator.Query.Interfaces;
using ArturRios.Moneta.Query.Handlers;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Query.Output;
using ArturRios.Moneta.Query.Validation;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;

namespace ArturRios.Moneta.Query.Registration;

public static class QueryRegistration
{
    /// <summary>Registers the query mediator and the query handlers; each use case adds its own.</summary>
    public static IServiceCollection AddQueryHandlers(this IServiceCollection services)
    {
        services.AddScoped<QueryMediator>();
        services.AddScoped<IQueryHandlerAsync<GetHealthReportQuery, HealthReportQueryOutput>, GetHealthReportQueryHandler>();

        // UC-01.
        services.AddScoped<IValidator<ListSellerInvitationsQuery>, ListSellerInvitationsQueryValidator>();
        services.AddScoped<IPaginatedQueryHandlerAsync<ListSellerInvitationsQuery, SellerInvitationQueryOutput>,
            ListSellerInvitationsQueryHandler>();

        // UC-02.
        services.AddScoped<IQueryHandlerAsync<GetInvitationQuery, InvitationQueryOutput>, GetInvitationQueryHandler>();
        services.AddScoped<IQueryHandlerAsync<ListMySellersQuery, SellerMembershipsQueryOutput>,
            ListMySellersQueryHandler>();

        // UC-03.
        services.AddScoped<IValidator<ListPlatformSellersQuery>, ListPlatformSellersQueryValidator>();
        services.AddScoped<IPaginatedQueryHandlerAsync<ListPlatformSellersQuery, PlatformSellerQueryOutput>,
            ListPlatformSellersQueryHandler>();

        // UC-04.
        services.AddScoped<IQueryHandlerAsync<ListMembersQuery, MembersQueryOutput>, ListMembersQueryHandler>();
        services.AddScoped<IQueryHandlerAsync<GetSellerSettingsQuery, SellerSettingsQueryOutput>,
            GetSellerSettingsQueryHandler>();

        // UC-08.
        services.AddScoped<IQueryHandlerAsync<ListPaymentAccountsQuery, PaymentAccountsQueryOutput>,
            ListPaymentAccountsQueryHandler>();
        services.AddScoped<IQueryHandlerAsync<ListPaymentCompaniesQuery, PaymentCompaniesQueryOutput>,
            ListPaymentCompaniesQueryHandler>();

        // UC-09.
        services.AddScoped<IQueryHandlerAsync<ListPaymentOrdersQuery, PaymentOrdersQueryOutput>,
            ListPaymentOrdersQueryHandler>();

        // UC-11.
        services.AddScoped<IQueryHandlerAsync<GetManualPixQuery, ManualPixQueryOutput>, GetManualPixQueryHandler>();

        // UC-24.
        services.AddScoped<IQueryHandlerAsync<ManualPixPaymentsQuery, ManualPixPaymentsQueryOutput>,
            ManualPixPaymentsQueryHandler>();

        // UC-16.
        services.AddScoped<IQueryHandlerAsync<ListProductsQuery, ProductsQueryOutput>, ListProductsQueryHandler>();

        // UC-18.
        services.AddScoped<IQueryHandlerAsync<ListCouponsQuery, CouponsQueryOutput>, ListCouponsQueryHandler>();

        // UC-13.
        services.AddScoped<IQueryHandlerAsync<ListIntegrationsQuery, IntegrationsQueryOutput>,
            ListIntegrationsQueryHandler>();
        services.AddScoped<IQueryHandlerAsync<ListDeliveriesQuery, DeliveriesQueryOutput>,
            ListDeliveriesQueryHandler>();

        // UC-19.
        services.AddScoped<IQueryHandlerAsync<ListAppProductsQuery, AppProductsQueryOutput>,
            ListAppProductsQueryHandler>();
        services.AddScoped<IQueryHandlerAsync<GetAppSubscriptionQuery, AppSubscriptionQueryOutput>,
            GetAppSubscriptionQueryHandler>();
        services.AddScoped<IQueryHandlerAsync<GetAppCheckoutQuery, AppCheckoutQueryOutput>,
            GetAppCheckoutQueryHandler>();

        // UC-28.
        services.AddScoped<IQueryHandlerAsync<ListCustomerChangePricesQuery, CustomerChangePricesQueryOutput>,
            ListCustomerChangePricesQueryHandler>();

        // UC-30.
        services.AddScoped<IQueryHandlerAsync<GetBillPageQuery, BillPageQueryOutput>, GetBillPageQueryHandler>();

        // UC-39.
        services.AddScoped<IQueryHandlerAsync<ListCustomerSubscriptionsQuery, CustomerSubscriptionsQueryOutput>,
            ListCustomerSubscriptionsQueryHandler>();
        services.AddScoped<IQueryHandlerAsync<ListCustomerBillsQuery, CustomerBillsQueryOutput>,
            ListCustomerBillsQueryHandler>();
        services.AddScoped<IQueryHandlerAsync<GetCustomerReceiptQuery, CustomerReceiptQueryOutput>,
            GetCustomerReceiptQueryHandler>();

        // UC-40.
        services.AddScoped<IQueryHandlerAsync<SearchSellerCustomersQuery, SellerCustomersQueryOutput>,
            SearchSellerCustomersQueryHandler>();
        services.AddScoped<IQueryHandlerAsync<GetSellerCustomerQuery, SellerCustomerQueryOutput>,
            GetSellerCustomerQueryHandler>();
        services.AddScoped<IQueryHandlerAsync<ExportSellerCustomerQuery, CustomerExportQueryOutput>,
            ExportSellerCustomerQueryHandler>();
        services.AddScoped<IQueryHandlerAsync<FindAppCustomersQuery, AppCustomersQueryOutput>,
            FindAppCustomersQueryHandler>();
        services.AddScoped<IQueryHandlerAsync<GetAppCustomerQuery, AppCustomerQueryOutput>,
            GetAppCustomerQueryHandler>();

        // UC-43.
        services.AddScoped<IQueryHandlerAsync<ChargedReportQuery, ChargedReportQueryOutput>,
            ChargedReportQueryHandler>();
        services.AddScoped<IQueryHandlerAsync<FailuresReportQuery, FailuresReportQueryOutput>,
            FailuresReportQueryHandler>();
        services.AddScoped<IQueryHandlerAsync<DueReportQuery, DueReportQueryOutput>, DueReportQueryHandler>();

        // UC-35.
        services.AddScoped<IQueryHandlerAsync<DisputesQuery, DisputesQueryOutput>, DisputesQueryHandler>();

        // UC-44.
        services.AddScoped<IQueryHandlerAsync<ChangeHistoryQuery, ChangeHistoryQueryOutput>, ChangeHistoryQueryHandler>();
        services.AddScoped<IQueryHandlerAsync<GetCustomerDetailsQuery, CustomerDetailsQueryOutput>,
            GetCustomerDetailsQueryHandler>();
        services.AddScoped<IQueryHandlerAsync<ListCustomerMethodsQuery, CustomerMethodsQueryOutput>,
            ListCustomerMethodsQueryHandler>();

        // UC-20.
        services.AddScoped<IQueryHandlerAsync<GetCheckoutPageQuery, CheckoutPageQueryOutput>,
            GetCheckoutPageQueryHandler>();

        return services;
    }
}
