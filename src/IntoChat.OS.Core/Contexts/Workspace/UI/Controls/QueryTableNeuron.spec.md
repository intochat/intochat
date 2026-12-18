# Query table

A control neuron: a table that stores a query, not rows. It owns the filter, the sort (column and direction) and the page, and signals
TableChanged on every change. Its title, the columns it shows and where its rows come from are props its parent writes on the child node;
the parent refuses a Sort naming a column the props do not show (control.unknownColumn) and a Page below 1 (control.pageOutOfRange).

The rows come from one of two places. Inline rows (props Rows, each with an id and cells) are the parent's: the neuron never reads or
holds them, and the client filters, sorts and pages them by the stored query, because a control sees its props only while a command
runs and so cannot draw rows that change with the parent. Without inline rows the rows are read from the table source at the props'
address. Render runs inside the save and cannot await, so each command asks the source for the new page before it saves the query,
and holds that one page in a field that is never persisted. After a reactivation the view says it is not loaded; the client sends a
Page for the current page on first drawing it, which reads it again. A command without props, an address that names no table source
of this brain (never called), or a source that throws is logged and drawn as the table's error line; it never fails the command or
the render.

An inline row can be selected by id: SelectRow stores the id and signals RowSelected, or, when the parent owns the selection (props
SelectedRowId), only signals it. The parent refuses an id its props do not hold (control.unknownRow); a table that reads a source has
no row ids, so it refuses every SelectRow. Named QueryTable because a `dataTable` data node already exists; it draws as a
queryTableView.
