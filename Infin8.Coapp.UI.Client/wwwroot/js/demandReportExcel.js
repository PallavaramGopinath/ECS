// Demand reports have at most 15 columns (A through O).
const columnName = index => String.fromCharCode(65 + index);

function textCell(ref, value, bold) {
    // Escape literal Excel character escapes before encoding XML control characters.
    const text = value.replace(/_x[0-9a-f]{4}_/gi, match => "_x005F_" + match.slice(1))
        .replace(/[\u0000-\u0008\u000B\u000C\u000E-\u001F\uFFFE\uFFFF]/g,
            ch => "_x" + ch.charCodeAt(0).toString(16).padStart(4, "0") + "_")
        .replaceAll("&", "&amp;").replaceAll("<", "&lt;").replaceAll(">", "&gt;");
    return `<c r="${ref}" s="${bold ? 1 : 2}" t="inlineStr"><is><t xml:space="preserve">${text}</t></is></c>`;
}

export function readWorksheet(section, groupSeparator, decimalSeparator, negativeSign) {
    const table = section.querySelector("table");
    const columnCount = Array.from(table.rows[0].cells).reduce((sum, cell) => sum + cell.colSpan, 0);
    const widths = Array(columnCount).fill(10);
    const rows = [];
    const merges = [];

    function addMerge(row, column, span) {
        if (span > 1) {
            merges.push(`<mergeCell ref="${columnName(column)}${row}:${columnName(column + span - 1)}${row}"/>`);
        }
    }

    for (const heading of section.querySelectorAll("header > *, .vertical-report-title")) {
        const row = rows.length + 1;
        rows.push(`<row r="${row}">${textCell("A" + row, heading.textContent.trim(), true)}</row>`);
        addMerge(row, 0, columnCount);
    }

    for (const [label, iso] of [["Due date", section.dataset.dueDate], ["Calculation date", section.dataset.calculationDate]]) {
        if (!iso) continue;
        const row = rows.length + 1;
        const serial = (Date.parse(iso + "T00:00:00Z") - Date.UTC(1899, 11, 30)) / 86400000;
        rows.push(`<row r="${row}">${textCell("A" + row, label, true)}<c r="B${row}" s="5"><v>${serial}</v></c></row>`);
    }

    for (const tr of table.rows) {
        const row = rows.length + 1;
        const cells = [];
        let column = 0;
        const header = tr.parentElement === table.tHead;
        const bold = header || tr.parentElement === table.tFoot ||
            tr.matches(".office-heading, .member-total, .office-total, .grand-total");

        for (const cell of tr.cells) {
            const ref = columnName(column) + row;
            const value = (header ? cell.innerText : cell.textContent).trim().replace(/\s*\n\s*/g, " ");
            if (value) {
                // Only quantitative cells are right-aligned in these layouts. IDs always stay text.
                if (!header && cell.matches(".num, .text-end")) {
                    const raw = value.replaceAll(groupSeparator, "").replace(decimalSeparator, ".").replace(negativeSign, "-");
                    const number = Number(raw);
                    if (!Number.isFinite(number)) throw new Error("Invalid report number");
                    const style = value.includes(decimalSeparator) ? (bold ? 4 : 3) : (bold ? 1 : 0);
                    cells.push(`<c r="${ref}" s="${style}"><v>${number}</v></c>`);
                } else {
                    cells.push(textCell(ref, value, bold));
                }
                if (cell.colSpan === 1) widths[column] = Math.max(widths[column], Math.min(value.length + 3, 60));
            }
            addMerge(row, column, cell.colSpan);
            column += cell.colSpan;
        }
        rows.push(`<row r="${row}">${cells.join("")}</row>`);
    }

    const cols = widths.map((width, i) => `<col min="${i + 1}" max="${i + 1}" width="${width}" customWidth="1"/>`);
    return '<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">' +
        `<cols>${cols.join("")}</cols><sheetData>${rows.join("")}</sheetData>` +
        `<mergeCells count="${merges.length}">${merges.join("")}</mergeCells></worksheet>`;
}

export function printSalaryCopy(frame) {
    if (!frame?.contentDocument?.querySelector("table")) throw new Error("Missing salary list");
    frame.contentWindow.print();
}
