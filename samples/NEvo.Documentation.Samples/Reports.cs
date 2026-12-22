using LanguageExt;
using NEvo.Authorization;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Queries;

namespace Shop.Invoicing;

// ===================================================================================================================
// 1. Basic unscoped authorization
// ===================================================================================================================
public sealed record ReportFile(string Name, byte[] Content);
public interface IReportGenerator { Task<Either<Exception, ReportFile>> ExportAsync(CancellationToken ct); }

[RequirePermission<ExportReports>]                                     // message level: 403 before the handler runs
public sealed record ExportReport : Query<ReportFile>;

public sealed class ExportReportHandler(IReportGenerator reports) : IQueryHandler<ExportReport, ReportFile>
{
    public Task<Either<Exception, ReportFile>> HandleAsync(ExportReport query, IMessageContext context, CancellationToken ct) =>
        reports.ExportAsync(ct);                                       // nothing authorization-related left to write
}

public sealed class ReportService(IAuthorizer authorizer, IReportGenerator reports)   // the same check without Messaging
{
    public Task<Either<Exception, ReportFile>> ExportAsync(CancellationToken ct) =>
        authorizer.For<ExportReports>().EnsureGrantedAsync(ct)
            .BindAsync(_ => reports.ExportAsync(ct));
}
