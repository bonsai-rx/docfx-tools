# docfx-tools

A docfx template and scripts for building package documentation websites. The template extends `modern` with custom styles, workflow containers and reference page layouts, and the scripts generate workflow images and API reference pages.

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

When `_appLogoUrl` points to another site, `Navbar.init()` links the site name in the navbar to the home page.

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

The script documents every package placed under the search paths, unless the packages are specified as arguments or in `[tool.docfx-tools]`. Packages of a project that declares a `Private ::` classifier, such as `Private :: Do Not Upload`, are left out. The generated table of contents has a node for each package that contains its classes and enums.

### Generating an operator reference

The `generate-operator-reference.cs` script writes a reference page for each Bonsai operator in a package, listing its overloads and properties. Each page keeps the UID of the C# type, and each row the UID of its C# method or property, so existing links resolve to the new pages. The script is a .NET file-based app and runs with the .NET 10 SDK without further setup. All arguments are optional and default to the assemblies built under `artifacts/bin`. Run the script with `--help` for details.

```ps1
dotnet run .\bonsai-docfx\scripts\generate-operator-reference.cs -- --filter filter.yml
```

Each page shows the node of its operator next to the title, with a button copying the node into the clipboard. Export the operator icons with the `Export-Image.ps1` script:

```ps1
.\bonsai-docfx\scripts\Export-Image.ps1 "..\artifacts\bin\PackageName\release_net472" -workflowPath "..\artifacts\docs\operators" -icon
```

Each page also links to the source code of its operator when the assembly is built with a portable PDB and Source Link.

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

The script also lists the operators of each namespace on its namespace page. Include these lists in the `build.overwrite` section:

```json
      {
        "src": "../artifacts/docs/operators/",
        "dest": "operators",
        "files": "namespaces/*.md"
      }
```

Then add the generated table of contents and the C# API to a section of the site, for example in a `reference/toc.yml`, and include the generated list of operators in the `index.md` page opening the section:

```yml
- href: ../../artifacts/docs/operators/toc.yml
- href: ../../artifacts/docs/api/toc.yml
```

```md
# Operators

[!INCLUDE [](../../artifacts/docs/operators/operators.md)]
```

The template merges the namespaces of both into a single tree. Each namespace opens its namespace page, with its operators, classes, structs and other types in a group for each kind. The list of operators has a heading for each namespace.

To keep the namespaces of different languages apart, add an entry with only a name before the entries of each language. Each of these entries is shown as a label, and namespaces are merged only with others under the same label:

```yml
- name: Bonsai
- href: ../../artifacts/docs/operators/toc.yml
- href: ../../artifacts/docs/api/toc.yml
- name: Python
- href: ../../artifacts/docs/python/toc.yml
```

The generated `filter.yml` excludes the C# pages of the documented operators, followed by the rules of the filter specified with `--filter`. Run the script before `docfx metadata`, and use the generated filter in the `metadata` section of `docfx.json`:

```json
      "filter": "../artifacts/docs/operators/filter.yml"
```

Property editors and type converters link to their own pages when a cross-reference map of the site knows them. Editors in `.Design` assemblies need no build dependency: add the map of a site that documents them to the `xref` section of `docfx.json`, such as the Bonsai documentation for the editors of the Bonsai standard library:

```json
      "https://bonsai-rx.org/docs/xrefmap.yml"
```

Editors and converters that are not public are shown by name only. An article with the same UID in its front matter can be used to document them, so operator pages link to that article:

```md
---
uid: Bonsai.Design.MappingCollectionEditor
---
```

#### Declaring the overloads of an expression builder

The types of an expression builder are determined when the workflow is built. An overwrite file for the operator can declare its overloads in the notation of the reference pages, and they replace the generic description of the builder:

```md
---
uid: Bonsai.Reactive.Accumulate
overloads:
- signature: Accumulate(T) -> T
  summary: Computes the cumulative sum of all the values in the sequence and returns each intermediate result.
  typeParameters:
  - id: T
    description: The type of the values in the sequence, which must define an addition operator.
---
```

In a signature, C# keywords, such as `double`, and full type names, such as `System.Collections.Generic.IList<T>`, link to their reference pages.

> [!NOTE]
> Quote a signature that ends with a `where` clause, because YAML does not accept a colon followed by a space in an unquoted value. If a signature cannot be read, the build fails.

## Extending reference pages

A custom template listed after `bonsai-docfx/template` can transform pages before they are rendered by adding a module in one of these files:

- `UniversalReference.{name}.js` for UniversalReference pages
- `ManagedReference.{name}.js` for C# API pages
- `toc.{name}.js` for tables of contents

> [!WARNING]
> Make sure to use a new name, since a file with the same name as a module of this template replaces that module.

Each module assigns a `preTransform` or `postTransform` function to `exports`:

```js
exports.postTransform = function (model) {
  return model;
}
```

Register the module in the `token.json` of the template, under a key that ends in `UniversalReferenceTransform`, `ManagedReferenceTransform` or `TocTransform`:

```json
{
  "exampleUniversalReferenceTransform": "UniversalReference.example.js"
}
```

Registered transforms run after the modules declared in this template, following the declaration order in `docfx.json`. Every transform runs on all pages of its kind, so it needs to check which ones to process and leave any other page unchanged. If two templates use the same key, only the module registered last runs.

### Rendering a page as tables

A transform can render a page as a set of tables by assigning a `tableReference` object to the model. The page keeps its own title, summary, conceptual content and remarks, and any members left in `children` are listed after the tables. All reference pages of this template use it for all of their content.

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

Each table starts with a heading at the specified `level`. Below the heading come the `intro` paragraph, a row of `details` and the `sectionHtml` fragment, each shown only when it is not empty, and then the table. A row with a non-empty `uid` becomes the anchor of that UID, so links to it resolve.

> [!IMPORTANT]
> Define every property of each table and row, even when it is empty. A missing property takes the value of the same name from the enclosing object, so a section without `details` would show the details of the page.

A section can list its entries with a `jumplist` of objects with `id`, `uid`, `term` and `description`, each rendered as a term followed by its description. The term of an entry with a non-empty `uid` becomes the anchor of that UID. Its `anchors`, objects with `id` and `uid`, add anchors for more UIDs.

Two optional properties apply to a section: `headingUid` styles its heading as a member heading, and `sourceHref` adds a source code link to its heading.

The `tableReference` object also accepts these optional properties:

- `shortTitle` replaces the title in the page heading only, keeping the full title in the browser tab and the table of contents.
- `node`, an object with `image`, `workflow` and `label`, shows the image of a workflow node next to the title, with a button that copies the workflow and shows `label` as its tooltip.
- `aliases`, a list of objects with `id` and `uid`, adds anchors for other UIDs that the page documents.
- `headerDetails`, a list of objects with `term` and `description`, renders a line of details below the title, such as the namespace and the package.
- `declaration`, an HTML fragment, renders a declaration line above the summary, such as the name of the type and its base.
- `codeDeclaration`, an object with `language` and `code`, renders the declaration as a highlighted code block above the summary.
- `details`, a list of objects with `term` and `description`, renders a row of details below the summary.
- `conceptualHeading` adds a section heading above the conceptual content, with an anchor derived from its text.
- `conceptualFirst` renders the conceptual content before the tables instead of after them.