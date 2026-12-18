# docfx-tools

A docfx template for package documentation, patching the modern template to provide stylesheets and scripts for rendering custom workflow containers with copy functionality.

## How to use

To include this template in a docfx website, first clone this repository as a submodule:

```
git submodule add https://github.com/bonsai-rx/docfx-tools bonsai-docfx
```

Then modify `docfx.json` to include the template immediately after the modern template:

```json
    "template": [
      "default",
      "modern",
      "bonsai-docfx/template",
      "template"
    ],
```

Finally, import and call the modules inside your website `template/public` folder.

#### main.css
```css
@import "bonsai.css";
```

#### main.js
```js
import WorkflowContainer from "./workflow.js"
import Navbar from "./navbar.js"

export default {
    start: () => {
        WorkflowContainer.init();
        Navbar.init();
    }
}
```

When `_appLogoUrl` links the logo to another site, `Navbar.init()` gives the site name in the navbar its own link to the home page of the site.

## Scripts

This repository also provides helper scripts to automate several content generation steps for package documentation websites.

The PowerShell scripts require [PowerShell 7.4 or later](https://learn.microsoft.com/powershell/scripting/install/install-powershell), which is preinstalled on GitHub-hosted runners. Run them with `pwsh` rather than `powershell`, since `powershell` launches Windows PowerShell 5.1, which is not supported.

### Exporting workflow images

Exporting SVG images for all example workflows can be automated by placing all `.bonsai` files in a `workflows` folder and calling the below script pointing to the bin directory to include. A bonsai environment is assumed to be available in the `.bonsai` folder in the repository root. Run `Get-Help` on the script for details.

```ps1
.\scripts\Export-Image.ps1 "..\src\PackageName\bin\Release\net472"
```

### Generating a Python API reference

The `generate-python-api.py` script writes the API reference of a Python package as DocFX UniversalReference pages. The script declares its own dependencies, so it runs with [uv](https://docs.astral.sh/uv/) without further setup. All arguments are optional and default to values derived from the repository. Run the script with `--help` for details.

```ps1
uv run --locked .\scripts\generate-python-api.py
```

Include the generated files in the `build.content` section of `docfx.json`:

```json
      {
        "src": "../artifacts/docs/python/",
        "dest": "python",
        "files": "**/*.yml"
      }
```

Then add the API reference to the top-level `toc.yml`:

```yml
- name: Python API
  href: ../artifacts/docs/python/
```

The script documents every package found under the search paths, unless the packages are specified as arguments or in `[tool.docfx-tools]`. Packages of a project that declares a `Private ::` classifier, such as `Private :: Do Not Upload`, are left out. The generated table of contents has a node for each package, with its classes below it.

To add the API reference of a single package as a section of another table of contents, run the script with `--flat-toc` so the classes are listed without a node for the package. Then set `href` to the generated `toc.yml` instead of its folder, and use `topicUid` to open the package page:

```yml
- name: Python API
  href: ../artifacts/docs/python/toc.yml
  topicUid: mypackage
```

### Generating an operator reference

The `generate-operator-reference.cs` script writes a reference page for each Bonsai operator in a package, listing its overloads and properties. Each page keeps the UID of the C# type, and each row the UID of its C# method or property, so existing links resolve to the new pages. The script is a .NET file-based app and runs with the .NET 10 SDK without further setup. All arguments are optional and default to the assemblies built under `artifacts/bin`. Run the script with `--help` for details.

```ps1
dotnet run .\bonsai-docfx\scripts\generate-operator-reference.cs -- --filter filter.yml
```

Each page shows the node of its operator next to the title, with a button copying the node into the clipboard. Export the node images with the `Export-Image.ps1` script:

```ps1
.\bonsai-docfx\scripts\Export-Image.ps1 "..\artifacts\bin\PackageName\release_net472" -workflowPath "..\artifacts\docs\operators"
```

Include the generated pages in the `build.content` section of `docfx.json`, and the node workflows and images in the `build.resource` section:

```json
      {
        "src": "../artifacts/docs/operators/",
        "dest": "operators",
        "files": "**/*.yml",
        "exclude": "filter.yml"
      }
```

```json
      {
        "src": "../artifacts/docs/operators/",
        "dest": "operators",
        "files": [ "*.bonsai", "*.svg" ]
      }
```

Then add the generated table of contents to a section of the site, for example a `reference/toc.yml` next to the C# API, and include the generated list of operators in the page opening it:

```yml
- name: Operators
  href: ../../artifacts/docs/operators/toc.yml
  topicHref: index.md
- name: C# API
  href: ../../artifacts/docs/api/toc.yml
```

```md
# Operators

[!INCLUDE [](../../artifacts/docs/operators/operators.md)]
```

The generated table of contents has a node for each namespace, with its operators below it, and the list of operators has a heading for each namespace. For a package with a single namespace, run the script with `--flat-toc` to list the operators without a node or heading for the namespace.

The generated `filter.yml` excludes the C# pages of the documented operators, followed by the rules of the filter specified with `--filter`. Run the script before `docfx metadata`, and use the generated filter in the `metadata` section of `docfx.json`:

```json
      "filter": "../artifacts/docs/operators/filter.yml"
```

Property editors and type converters link to their own pages when a cross-reference map of the site knows them. Editors in `.Design` assemblies need no build dependency: add the map of a site that documents them to the `xref` section of `docfx.json`, such as the Bonsai documentation for the editors of the Bonsai standard library:

```json
      "https://bonsai-rx.org/docs/xrefmap.yml"
```

## Extending UniversalReference pages

A custom template listed after `bonsai-docfx/template` can transform UniversalReference pages without replacing `UniversalReference.extension.js`. Add a module named `UniversalReference.{name}.js` to the template, where the name is anything other than `common` or `extension`, and assign a `preTransform` or `postTransform` function to `exports`:

```js
exports.postTransform = function (model) {
  return model;
}
```

Then register the module in the `token.json` of the template, under a key that ends in `UniversalReferenceTransform`:

```json
{
  "exampleUniversalReferenceTransform": "UniversalReference.example.js"
}
```

A transform can use the functions of the `UniversalReference.helpers.js` module:

```js
var { getTable, getDetails, getMembers, getValue } = require('./UniversalReference.helpers.js');
```

- `getTable` builds a table from a list of items and a list of columns, each with a `header` and a `cell` function, and leaves out the columns that are empty in every row.
- `getJumplist` builds a list from a list of items, with a `term` and a `description` function returning the value of each part of an entry.
- `getDetails` builds the details row from an object whose keys are the terms, in order, leaving out empty values, and `formatDetails` renders such a row as HTML for use inside an entry.
- `getMembers` returns the members of the page, and `getValue` the value of a property that can differ by language, such as `name`.

A cell or detail value is escaped as text, unless it is an object: `{ code: value }` renders the value as code, and `{ html: value }` inserts it as HTML.

Registered transforms run after the transforms of this template, in the order of their templates in `docfx.json`. Every transform runs on every UniversalReference page, so a transform for one kind of page should return any other page unchanged. A template that declares the same key as an earlier template replaces its transform.

### Rendering a page as tables

A transform can render a page as a set of tables by assigning a `tableReference` object to the model. The page keeps its own title, summary, conceptual content and remarks, and any members left in `children` are listed after the tables. Enum pages of the Python API reference use this to list their values.

```js
model.tableReference = {
  tables: [{
    level: 2,
    id: 'values',
    heading: 'Values',
    intro: '',
    columns: [{ header: 'Name' }, { header: 'Value' }],
    rows: [{ id: 'Red', uid: 'example.Color.Red', cells: [{ html: '<code>Red</code>' }, { html: '1' }] }]
  }]
};
```

Each table is rendered with a section heading of the specified `level`, followed by the `intro` paragraph when it is not empty. A row with a non-empty `uid` becomes the anchor of that UID, so links to it resolve. Every table and row has to define all of its properties, even when empty, since a missing value is looked up on the enclosing objects instead.

A section can list its entries instead of tabulating them, with a `jumplist` of objects with `id`, `uid`, `term` and `description`, each rendered as a term followed by its description. The term becomes the anchor of the UID, as a table row does.

The `tableReference` object also accepts six optional properties:

- `shortTitle` replaces the title in the page heading only, keeping the full title in the browser tab and the table of contents.
- `aliases`, a list of objects with `id` and `uid`, adds anchors for other UIDs that the page documents.
- `declaration`, an HTML fragment, renders a declaration line above the summary, such as the name of the type and its base.
- `details`, a list of objects with `term` and `description`, renders a row of details below the summary.
- `conceptualHeading` adds a section heading above the conceptual content, with an anchor derived from its text.
- `conceptualFirst` renders the conceptual content before the tables instead of after them.