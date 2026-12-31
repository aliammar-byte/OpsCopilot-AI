# Fictional import sample data

This package contains 1,000 records for each of ten operational record types and a separate, linked workspace dataset of 1,000 records. All content is fictional; email addresses use the reserved example.test domain.

Choose CSV or JSON for a dataset. They represent the same records; importing both formats is unnecessary. Module files are independent and contain no mandatory references to other samples. The workspace file includes valid department/employee, supplier/product, product/purchase and employee/leave references.

The workspace contains 20 departments, 80 suppliers, 180 employees, 180 products, 120 purchases, 100 leave requests, 120 expenses, 100 tasks, 50 policies and 50 document metadata records. Document binaries must be uploaded through Knowledge base.

Source IDs, titles, module codes and email addresses are unique across the eleven datasets. Workspace and standalone module namespaces are separate. Keep source IDs unchanged when retrying. Normal permissions, validation and approval requirements still apply. Use an empty test workspace to explore these large samples.

From the repository root, I can generate a fresh namespace and rebuild every file with:

```powershell
python tools/generate-import-samples.py
```

Each file stays within the 2-MiB and 1,000-row import limits. Files are downloadable from each module's import panel; workspace files and the complete ZIP are on the Workspace import page. See docs/imports.md in the repository for the full field reference.

Author: Ali Ammar.
