using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Migrations.Operations.Builders;

namespace MigrationGuard.LockLab;

/// <summary>Columns of <c>order_notes</c>, the table a case creates itself. <c>CreateTable</c> names the columns
/// after the declared properties, so they are in lower case and the type is not a record.</summary>
internal sealed class OrderNotes(
    OperationBuilder<AddColumnOperation> id,
    OperationBuilder<AddColumnOperation> orderId,
    OperationBuilder<AddColumnOperation> body)
{
    public OperationBuilder<AddColumnOperation> id { get; } = id;

    public OperationBuilder<AddColumnOperation> order_id { get; } = orderId;

    public OperationBuilder<AddColumnOperation> body { get; } = body;
}
