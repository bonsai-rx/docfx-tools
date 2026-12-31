$resolver = New-Object System.Xml.Resolvers.XmlPreloadedResolver
$svgDtdUri = $resolver.ResolveUri("http://www.w3.org/Graphics/SVG/1.1/DTD/", "svg11.dtd")
$svgDtd = Get-Content (Join-Path $PSScriptRoot "svg11.dtd")
$resolver.Add($svgDtdUri, $svgDtd)

function Import-Svg([string]$svgFile)
{
    $svgDOM = New-Object System.Xml.XmlDocument
    $settings = New-Object System.Xml.XmlReaderSettings
    $settings.XmlResolver = $resolver
    $settings.MaxCharactersFromEntities = 0;
    $settings.DtdProcessing = [System.Xml.DtdProcessing]::Parse
    $textReader = [System.IO.File]::OpenText($svgFile)
    $xmlReader = [System.Xml.XmlReader]::Create($textReader, $settings)
    try {
        $svgDOM.Load($xmlReader)
    }
    finally {
        $xmlReader.Close()
        $textReader.Close()
    }
    return $svgDOM
}

function Convert-Svg([string]$svgFile, [switch]$icon)
{
    $svgDOM = Import-Svg $svgFile
    $namespaceURI = $svgDOM.DocumentElement.NamespaceURI
    $nsmgr = New-Object System.Xml.XmlNamespaceManager($svgDOM.NameTable)
    $nsmgr.AddNamespace("svg", $namespaceURI)

    # set transparent background
    $svgDOM.svg.rect.style = "fill:none;"

    # set responsive text style
    $svgStyle = $svgDOM.CreateElement("style", $namespaceURI)
    $svgStyle.InnerText = "text { fill: #000; } @media (prefers-color-scheme: dark) { text { fill: #eee; } }"
    [void]$svgDOM.SelectSingleNode("/svg:svg", $nsmgr).PrependChild($svgStyle)

    # remove default text style from all text nodes
    foreach ($textElement in $svgDOM.SelectNodes("//svg:text", $nsmgr)) {
        $textElement.style = $textElement.style.replace("fill:rgb(0,0,0);", "")
    }

    # remove the operator label from icons
    if ($icon) {
        foreach ($textElement in @($svgDOM.SelectNodes("//svg:text", $nsmgr))) {
            [void]$textElement.ParentNode.RemoveChild($textElement)
        }
    }

    # extend the image to everything drawn, keeping the label area of the exported size
    $box = Get-SvgViewBox $svgDOM
    $bounds = Get-SvgBounds $svgDOM
    $left = [Math]::Min($box.Left, $bounds.Left)
    $top = [Math]::Min($box.Top, $bounds.Top)
    $right = [Math]::Max($box.Left + $box.Width, $bounds.Right)
    $bottom = [Math]::Max($box.Top + $box.Height, $bounds.Bottom)
    Set-SvgViewBox $svgDOM $left $top ($right - $left) ($bottom - $top)

    $svgDOM.Save($svgFile)
}

function Set-SvgIconBounds([string[]]$svgFiles)
{
    $icons = @(foreach ($svgFile in $svgFiles) {
        $svgDOM = Import-Svg $svgFile
        $bounds = Get-SvgBounds $svgDOM
        if ($null -eq $bounds.CenterX) {
            throw "Cannot find the operator in $svgFile"
        }
        [pscustomobject]@{ File = $svgFile; Document = $svgDOM; Bounds = $bounds }
    })

    if ($icons.Count -eq 0) {
        return
    }

    $left = ($icons | ForEach-Object { $_.Bounds.CenterX - $_.Bounds.Left } | Measure-Object -Maximum).Maximum
    $right = ($icons | ForEach-Object { $_.Bounds.Right - $_.Bounds.CenterX } | Measure-Object -Maximum).Maximum
    $up = ($icons | ForEach-Object { $_.Bounds.CenterY - $_.Bounds.Top } | Measure-Object -Maximum).Maximum
    $down = ($icons | ForEach-Object { $_.Bounds.Bottom - $_.Bounds.CenterY } | Measure-Object -Maximum).Maximum
    foreach ($icon in $icons) {
        Set-SvgViewBox $icon.Document ($icon.Bounds.CenterX - $left) ($icon.Bounds.CenterY - $up) ($left + $right) ($up + $down)
        $icon.Document.Save($icon.File)
    }
}

function Get-SvgViewBox([System.Xml.XmlDocument]$svgDOM)
{
    $root = $svgDOM.DocumentElement
    $viewBox = $root.GetAttribute("viewBox")
    if ($viewBox) {
        $values = @($viewBox.Trim() -split "[\s,]+" | ForEach-Object { [double]$_ })
        return [pscustomobject]@{ Left = $values[0]; Top = $values[1]; Width = $values[2]; Height = $values[3] }
    }
    return [pscustomobject]@{ Left = 0.0; Top = 0.0; Width = [double]$root.GetAttribute("width"); Height = [double]$root.GetAttribute("height") }
}

function Set-SvgViewBox([System.Xml.XmlDocument]$svgDOM, [double]$left, [double]$top, [double]$width, [double]$height)
{
    $culture = [Globalization.CultureInfo]::InvariantCulture
    $format = { param([double]$value) $value.ToString("0.###", $culture) }
    $root = $svgDOM.DocumentElement
    $root.SetAttribute("width", (& $format $width))
    $root.SetAttribute("height", (& $format $height))
    $root.SetAttribute("viewBox", "$(& $format $left) $(& $format $top) $(& $format $width) $(& $format $height)")
}

function Get-SvgBounds([System.Xml.XmlDocument]$svgDOM)
{
    $bounds = [pscustomobject]@{
        Left = [double]::PositiveInfinity
        Top = [double]::PositiveInfinity
        Right = [double]::NegativeInfinity
        Bottom = [double]::NegativeInfinity
        CenterX = $null
        CenterY = $null
        Area = 0.0
    }

    $root = $svgDOM.DocumentElement
    $group = @($root.ChildNodes | Where-Object { $_.LocalName -eq "g" -and $_.GetAttribute("id") -eq "root_group" })
    $elements = if ($group.Count -gt 0) { $group } else { @($root.ChildNodes | Where-Object { $_.LocalName -ne "rect" -or $_.GetAttribute("id") -ne "background" }) }
    foreach ($element in $elements) {
        Add-SvgElementBounds $bounds $element @(1.0, 0.0, 0.0, 1.0, 0.0, 0.0)
    }

    if ([double]::IsInfinity($bounds.Left)) {
        $box = Get-SvgViewBox $svgDOM
        $bounds.Left = $box.Left
        $bounds.Top = $box.Top
        $bounds.Right = $box.Left + $box.Width
        $bounds.Bottom = $box.Top + $box.Height
    }
    return $bounds
}

function Add-SvgElementBounds($bounds, $element, [double[]]$transform)
{
    if ($element -isnot [System.Xml.XmlElement]) {
        return
    }

    $matrix = Join-SvgTransform $transform (Get-SvgTransform $element)
    $xs = [System.Collections.Generic.List[double]]::new()
    $ys = [System.Collections.Generic.List[double]]::new()
    switch ($element.LocalName) {
        "g" {
            foreach ($child in $element.ChildNodes) {
                Add-SvgElementBounds $bounds $child $matrix
            }
            return
        }
        { $_ -in "text", "title", "desc", "defs", "style", "clipPath" } {
            return
        }
        { $_ -in "ellipse", "circle" } {
            $cx = [double]$element.GetAttribute("cx")
            $cy = [double]$element.GetAttribute("cy")
            $rx = if ($_ -eq "circle") { [double]$element.GetAttribute("r") } else { [double]$element.GetAttribute("rx") }
            $ry = if ($_ -eq "circle") { $rx } else { [double]$element.GetAttribute("ry") }
            $xs.Add($cx - $rx); $xs.Add($cx + $rx)
            $ys.Add($cy - $ry); $ys.Add($cy + $ry)
        }
        "rect" {
            $x = [double]$element.GetAttribute("x")
            $y = [double]$element.GetAttribute("y")
            $xs.Add($x); $xs.Add($x + [double]$element.GetAttribute("width"))
            $ys.Add($y); $ys.Add($y + [double]$element.GetAttribute("height"))
        }
        "line" {
            $xs.Add([double]$element.GetAttribute("x1")); $xs.Add([double]$element.GetAttribute("x2"))
            $ys.Add([double]$element.GetAttribute("y1")); $ys.Add([double]$element.GetAttribute("y2"))
        }
        { $_ -in "polyline", "polygon" } {
            $points = @($element.GetAttribute("points").Trim() -split "[\s,]+" | ForEach-Object { [double]$_ })
            for ($i = 0; $i + 1 -lt $points.Count; $i += 2) {
                $xs.Add($points[$i]); $ys.Add($points[$i + 1])
            }
        }
        "path" {
            Add-SvgPathPoints $element.GetAttribute("d") $xs $ys
        }
        default {
            throw "Cannot compute the bounds of SVG element '$($element.LocalName)'"
        }
    }

    if ($xs.Count -eq 0) {
        return
    }

    $style = $element.GetAttribute("style")
    $pad = 0.0
    if ($style -match "stroke:" -and $style -notmatch "stroke:none") {
        $pad = if ($style -match "stroke-width:([0-9.]+)") { [double]$Matches[1] / 2 } else { 0.5 }
    }

    $minX = ($xs | Measure-Object -Minimum).Minimum - $pad
    $maxX = ($xs | Measure-Object -Maximum).Maximum + $pad
    $minY = ($ys | Measure-Object -Minimum).Minimum - $pad
    $maxY = ($ys | Measure-Object -Maximum).Maximum + $pad
    $left = [double]::PositiveInfinity; $right = [double]::NegativeInfinity
    $top = [double]::PositiveInfinity; $bottom = [double]::NegativeInfinity
    foreach ($corner in @(@($minX, $minY), @($maxX, $minY), @($minX, $maxY), @($maxX, $maxY))) {
        $x = $matrix[0] * $corner[0] + $matrix[2] * $corner[1] + $matrix[4]
        $y = $matrix[1] * $corner[0] + $matrix[3] * $corner[1] + $matrix[5]
        $left = [Math]::Min($left, $x); $right = [Math]::Max($right, $x)
        $top = [Math]::Min($top, $y); $bottom = [Math]::Max($bottom, $y)
    }

    $bounds.Left = [Math]::Min($bounds.Left, $left)
    $bounds.Right = [Math]::Max($bounds.Right, $right)
    $bounds.Top = [Math]::Min($bounds.Top, $top)
    $bounds.Bottom = [Math]::Max($bounds.Bottom, $bottom)

    # the shape with the largest extent is the body of the operator
    $area = ($right - $left) * ($bottom - $top)
    if ($area -gt $bounds.Area) {
        $bounds.Area = $area
        $bounds.CenterX = ($left + $right) / 2
        $bounds.CenterY = ($top + $bottom) / 2
    }
}

function Get-SvgTransform([System.Xml.XmlElement]$element)
{
    $value = $element.GetAttribute("transform")
    if (-not $value) {
        return ,@(1.0, 0.0, 0.0, 1.0, 0.0, 0.0)
    }
    if ($value -match "^\s*matrix\(([^)]*)\)\s*$") {
        return ,@($Matches[1].Trim() -split "[\s,]+" | ForEach-Object { [double]$_ })
    }
    throw "Cannot compute the bounds of SVG transform '$value'"
}

function Join-SvgTransform([double[]]$outer, [double[]]$inner)
{
    return ,@(
        ($outer[0] * $inner[0] + $outer[2] * $inner[1]),
        ($outer[1] * $inner[0] + $outer[3] * $inner[1]),
        ($outer[0] * $inner[2] + $outer[2] * $inner[3]),
        ($outer[1] * $inner[2] + $outer[3] * $inner[3]),
        ($outer[0] * $inner[4] + $outer[2] * $inner[5] + $outer[4]),
        ($outer[1] * $inner[4] + $outer[3] * $inner[5] + $outer[5]))
}

function Add-SvgPathPoints([string]$data, $xs, $ys)
{
    $tokens = @([regex]::Matches($data, "[A-Za-z]|-?(?:[0-9]+\.?[0-9]*|\.[0-9]+)(?:[eE][-+]?[0-9]+)?") | ForEach-Object Value)
    $command = $null
    $x = 0.0
    $y = 0.0
    $i = 0
    while ($i -lt $tokens.Count) {
        if ($tokens[$i] -match "^[A-Za-z]$") {
            $command = $tokens[$i]
            $i++
            if ($command -eq "Z") {
                continue
            }
        }

        switch -CaseSensitive ($command) {
            "M" {
                $x = [double]$tokens[$i]; $y = [double]$tokens[$i + 1]; $i += 2
                $xs.Add($x); $ys.Add($y)
                $command = "L"
            }
            "L" {
                $x = [double]$tokens[$i]; $y = [double]$tokens[$i + 1]; $i += 2
                $xs.Add($x); $ys.Add($y)
            }
            "C" {
                $p = @($tokens[$i..($i + 5)] | ForEach-Object { [double]$_ })
                foreach ($value in (Get-CubicExtrema $x $p[0] $p[2] $p[4])) { $xs.Add($value) }
                foreach ($value in (Get-CubicExtrema $y $p[1] $p[3] $p[5])) { $ys.Add($value) }
                $x = $p[4]; $y = $p[5]; $i += 6
            }
            default {
                throw "Cannot compute the bounds of SVG path command '$command'"
            }
        }
    }
}

function Get-CubicExtrema([double]$p0, [double]$p1, [double]$p2, [double]$p3)
{
    $values = @($p0, $p3)
    $a = 3 * ($p3 - $p0) + 9 * ($p1 - $p2)
    $b = 6 * ($p0 - 2 * $p1 + $p2)
    $c = 3 * ($p1 - $p0)
    $roots = @()
    if ([Math]::Abs($a) -lt 1e-12) {
        if ([Math]::Abs($b) -gt 1e-12) {
            $roots += (- $c / $b)
        }
    }
    else {
        $discriminant = $b * $b - 4 * $a * $c
        if ($discriminant -ge 0) {
            $root = [Math]::Sqrt($discriminant)
            $roots += ((- $b + $root) / (2 * $a)), ((- $b - $root) / (2 * $a))
        }
    }

    foreach ($t in $roots) {
        if ($t -gt 0 -and $t -lt 1) {
            $u = 1 - $t
            $values += ($u * $u * $u * $p0 + 3 * $u * $u * $t * $p1 + 3 * $u * $t * $t * $p2 + $t * $t * $t * $p3)
        }
    }
    return $values
}