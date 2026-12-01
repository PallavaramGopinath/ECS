function saveAsFile(filename, byteArray, contentType = "application/pdf") {
    const blob = new Blob([byteArray], { type: contentType });

    const link = document.createElement("a");
    const url = URL.createObjectURL(blob);
    link.href = url;
    link.download = filename;

    // Append the link element to the document, trigger a click, and then clean up
    document.body.appendChild(link);
    link.click();
    document.body.removeChild(link);
    setTimeout(() => URL.revokeObjectURL(url), 10000);
}