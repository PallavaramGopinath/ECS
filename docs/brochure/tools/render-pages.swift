// Renders every page of a PDF to PNG for visual review (macOS, PDFKit; no other tools needed).
//   swift docs/brochure/tools/render-pages.swift <file.pdf> <out-dir> [dpi=150]
import Foundation
import PDFKit
import CoreGraphics
import ImageIO
import UniformTypeIdentifiers

let args = CommandLine.arguments
guard args.count >= 3, let doc = PDFDocument(url: URL(fileURLWithPath: args[1])) else {
    FileHandle.standardError.write("usage: render-pages.swift <file.pdf> <out-dir> [dpi]\n".data(using: .utf8)!)
    exit(1)
}
let outDir = URL(fileURLWithPath: args[2], isDirectory: true)
try? FileManager.default.createDirectory(at: outDir, withIntermediateDirectories: true)
let dpi = args.count > 3 ? Double(args[3]) ?? 150 : 150
let scale = dpi / 72.0

for i in 0..<doc.pageCount {
    guard let page = doc.page(at: i), let cgPage = page.pageRef else { continue }
    let box = page.bounds(for: .mediaBox)
    let w = Int((box.width * scale).rounded()), h = Int((box.height * scale).rounded())
    guard let ctx = CGContext(data: nil, width: w, height: h, bitsPerComponent: 8, bytesPerRow: 0,
                              space: CGColorSpace(name: CGColorSpace.sRGB)!,
                              bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) else { continue }
    ctx.setFillColor(CGColor(red: 1, green: 1, blue: 1, alpha: 1))
    ctx.fill(CGRect(x: 0, y: 0, width: w, height: h))
    ctx.interpolationQuality = .high
    ctx.scaleBy(x: scale, y: scale)
    ctx.translateBy(x: -box.minX, y: -box.minY)
    ctx.drawPDFPage(cgPage)
    guard let img = ctx.makeImage() else { continue }
    let url = outDir.appendingPathComponent(String(format: "page-%02d.png", i + 1))
    guard let dest = CGImageDestinationCreateWithURL(url as CFURL, UTType.png.identifier as CFString, 1, nil) else { continue }
    CGImageDestinationAddImage(dest, img, nil)
    CGImageDestinationFinalize(dest)
    print("\(url.lastPathComponent) \(w)x\(h)")
}
