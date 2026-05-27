# Technical Proposal: Consumer-Focused Content Disarm & Reconstruction (CDR)

This document outlines the architecture for integrating a local-first **Content Disarm and Reconstruction (CDR)** engine into the consumer edition of **Synz Phantom**.

## 1. Product Positioning
* **Enterprise (Synz Intercept)**: Hardware appliance focused on physical Ethernet wire-cutting for industrial OT environments.
* **Consumer (Synz Phantom)**: Software endpoint focused on in-line download sanitization. It removes malware, active content, and tracking elements from downloaded files so they remain functional but completely safe, operating entirely locally on the consumer's machine.

---

## 2. In-Line Architecture

```
[Packet Stream] ──► [C++ Packet Reader]
                           │
                           ▼
                  [HTTP/FTP Detector]
                           │
                           ├─► Normal Packet ──► Standard Network Stack
                           │
                           ▼ (Detects File Download in Progress)
                  [Stream Assembler] 
                           │
                           ▼ (Writes raw download byte-stream)
                  [Local Sandbox / Temporary Cache]
                           │
                           ▼
                 ┌─────────────────────────────────┐
                 │    Format-Specific Sanitizer    │
                 │                                 │
                 │   PDF   │   ZIP   │  DOCX / Office │
                 └────────────────┬────────────────┘
                                  │
                                  ▼ (Strips macros, scripts, metadata)
                        [Reconstructor Engine]
                                  │
                                  ▼ (Generates clean file)
                           [Consumer Disk]
```

---

## 3. Format-Specific Sanitization Pipelines

### A. Portable Document Format (PDF)
PDF files are a common vector for zero-day exploits because the PDF specification allows active content (Javascript, forms, and embedded flash/media).
* **Disarm Step**: Parse the PDF's cross-reference (xref) table. Locate and strip:
  * `/JS` and `/JavaScript` action dictionaries.
  * `/Launch` and `/AA` (Additional Actions) triggers.
  * `/URI` actions linking to external malicious phishing links.
* **Reconstruct Step**: Re-write the PDF object catalog structure, omitting the stripped dictionary nodes, and rebuild the xref table. The consumer receives a static PDF with identical text and images, but zero scripting capability.

### B. Microsoft Office Documents (DOCX, XLSX, PPTX)
Modern Office files are compressed ZIP containers containing XML structures (OpenXML standard).
* **Disarm Step**: Extract the file in-memory. Parse the folder structure:
  * Delete `word/_rels/vbaProject.bin.rels` and `word/vbaProject.bin` (which house VBA macros).
  * Scan `word/document.xml` for external relationship references (`TargetMode="External"`) linking to remote template injections.
* **Reconstruct Step**: Re-zip the OpenXML folder tree. The user gets a macro-free Word/Excel document that opens without security warnings.

### C. Archive Files (ZIP, RAR, 7z)
Archives are often used to bypass email/browser security filters by hiding scripts and executables inside.
* **Disarm Step**: Unpack the archive. Scan individual files:
  * If an executable (`.exe`, `.scr`, `.bat`, `.lnk`) is found disguised inside (e.g., `invoice.pdf.exe`), isolate or delete it.
  * If a document is found, run it through the PDF/Office sanitizers.
* **Reconstruct Step**: Repackage the safe files back into a clean archive.

---

## 4. Integration with C++ Edge Interceptor

1. **Detection**: The C++ orchestrator monitors TCP streams for HTTP response headers containing:
   * `Content-Disposition: attachment; filename="..."`
   * Or mime-types matching known document/archive extensions.
2. **Buffering**: The orchestrator pipes the TCP stream payload into an in-memory buffer rather than immediately releasing it to the socket.
3. **Processing**: Once the FIN packet for the file stream is received, the orchestrator triggers the CDR sanitizer on the buffered bytes.
4. **Delivery**: The sanitized bytes are then written to the socket interface or placed directly in the consumer's downloads directory.

---

## 5. Technical Advantages for Consumers
* **Zero-Cloud Dependency**: Scanning and sanitization happen 100% locally. No files are uploaded to third-party databases, ensuring complete data privacy.
* **Speed**: By using C++ libraries (e.g., `libzip`, custom lightweight XML/PDF parsers), sanitization of a 5MB document completes in under 15 milliseconds.
* **Resilience**: Even if the QGAN model flags a benign document, the document isn't deleted—it is simply stripped of active macros, allowing the consumer to read it safely.
