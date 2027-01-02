var common = require('./common.js');
var { getJumplist, getSection, getDetails, formatTypeCode, formatName, getValue, escapeHtml } = require('./UniversalReference.helpers.js');

var sections = {
  inClass: 'Classes',
  inEnum: 'Enums',
  inConstructor: 'Constructor',
  inField: 'Attributes',
  inProperty: 'Properties',
  inMethod: 'Methods',
  inFunction: 'Functions',
  inVariable: 'Variables'
};

exports.postTransform = function (model) {
  if ((model.langs || []).indexOf('python') < 0) return model;
  var kind = (model.type || '').toLowerCase();
  if (kind === 'package') {
    model.tableReference = getPackageReference(model);
    model.children = [];
  } else if (kind === 'class') {
    model.tableReference = getClassReference(model, kind);
    model.children = [];
  } else if (kind === 'enum' && model.tableReference) {
    var reference = getClassReference(model, kind);
    reference.tables = model.tableReference.tables;
    model.tableReference = reference;
  }
  return model;
}

function getPackageReference(model) {
  return {
    shortTitle: 'Package ' + getValue(model.name),
    details: [],
    tables: getGroups(model),
    conceptualFirst: true
  };
}

function getClassReference(model, kind) {
  var name = getValue(model.name);
  var bases = (getValue(model.inheritance) || []).map(function (entry) {
    return getValue(entry.type && entry.type.specName);
  }).filter(isPresent);
  return {
    shortTitle: (kind === 'enum' ? 'Enum ' : 'Class ') + name,
    headerDetails: getDetails({
      'Package': { html: '<xref uid="' + escapeHtml(getPackageUid(model)) + '"/>' }
    }),
    declaration: kind === 'enum' ? '' : formatTypeCode('class ' + formatName(escapeHtml(name)) + (bases.length > 0 ? '(' + bases.join(', ') + ')' : '')),
    details: [],
    tables: kind === 'enum' ? [] : getGroups(model),
    conceptualFirst: true
  };
}

function getGroups(model) {
  var tables = [];
  (model.children || []).forEach(function (group) {
    var heading = sections[group.typePropertyName];
    if (!heading) return;
    var items = group.children || [];
    if (group.typePropertyName === 'inClass' || group.typePropertyName === 'inEnum') {
      tables.push(getJumplist(group.id, heading, 2, items.map(function (item) { return { item: item }; }), function (entry) {
        return { html: '<code class="signature"><span class="signature-name"><xref uid="' + escapeHtml(entry.item.uid) + '" text="' + escapeHtml(getValue(entry.item.name)) + '"/></span></code>' };
      }, function (entry) {
        return { html: firstParagraph(entry.item.summary) };
      }, ''));
      return;
    }
    tables.push(getHeading(group.id, heading));
    items.forEach(function (item) {
      tables = tables.concat(getMemberSections(item));
    });
  });
  return tables.filter(isPresent);
}

function getHeading(id, heading) {
  return { id: id, heading: heading, level: 2, details: [], intro: '', sectionHtml: '', columns: [], rows: [], jumplist: [] };
}

function getMemberSections(item) {
  var id = common.getHtmlId(item.uid);
  var kind = (item.type || '').toLowerCase();
  var syntax = item.syntax || {};
  var member = getSection(id, getValue(item.name), 3, '<p>' + formatTypeCode(formatSignature(item)) + '</p>' + (item.summary || ''));
  member.sourceHref = item.sourceurl || '';
  member.headingUid = item.uid;
  var returns = getReturn(syntax);
  var returnType = returns ? getTypeHtml(returns.type) : '';
  var hasReturns = (kind === 'function' || kind === 'method') && returns && (returnType || returns.description);
  return [
    member,
    getJumplist(id + '_parameters', 'Parameters', 4, syntax.parameters || [], function (parameter) {
      return { html: formatTypeCode(formatParameter(parameter)) };
    }, getDescription, ''),
    hasReturns ? getJumplist(id + '_returns', 'Returns', 4, [returns], function () {
      return { html: formatTypeCode(returnType) };
    }, getDescription, '') : null,
    getJumplist(id + '_raises', 'Raises', 4, getList(item.exceptions), function (exception) {
      return { html: formatTypeCode(getTypeHtml(exception.type)) };
    }, getDescription, ''),
    getSection(id + '_examples', 'Examples', 4, getList(item.example).join('')),
    getSection(id + '_remarks', 'Remarks', 4, item.remarks)
  ].filter(isPresent);
}

function formatSignature(item) {
  var kind = (item.type || '').toLowerCase();
  var syntax = item.syntax || {};
  var name = formatName(escapeHtml(getValue(item.name)));
  var returns = getReturn(syntax);
  var type = returns ? getTypeHtml(returns.type) : '';
  if (kind === 'field' || kind === 'variable' || kind === 'property') {
    var content = getValue(syntax.content);
    var assignment = content.indexOf(' = ') >= 0 ? ' = ' + escapeHtml(content.slice(content.indexOf(' = ') + 3)) : '';
    return name + (type ? ': ' + type : '') + assignment;
  }
  return name + '(' + formatParameters(syntax) + ')' + (type && kind !== 'constructor' ? ' -&gt; ' + type : '');
}

function formatParameters(syntax) {
  var keywordOnly = /[(,]\s*\*\s*,\s*(\*{0,2}\w+)/.exec(getValue(syntax.content));
  var parameters = [];
  (syntax.parameters || []).forEach(function (parameter) {
    if (keywordOnly && parameter.id === keywordOnly[1]) parameters.push('*');
    parameters.push(formatParameter(parameter));
  });
  return parameters.join(', ');
}

function formatParameter(parameter) {
  var type = getTypeHtml(parameter.type);
  var value = parameter.defaultValue !== undefined && parameter.defaultValue !== null ? escapeHtml(parameter.defaultValue) : '';
  return escapeHtml(parameter.id) + (type ? ': ' + type : '') + (value ? (type ? ' = ' : '=') + value : '');
}

function getDescription(entry) {
  return { html: entry.description || '' };
}

function getReturn(syntax) {
  var value = syntax['return'];
  while (Array.isArray(value)) value = value[0] && value[0].lang ? value[0].value : value[0];
  return value;
}

function getList(values) {
  if (!Array.isArray(values)) return [];
  return values[0] && values[0].lang && Array.isArray(values[0].value) ? values[0].value : values;
}

function getTypeHtml(type) {
  if (!type) return '';
  if (typeof type === 'string') return '<xref uid="' + escapeHtml(type) + '"/>';
  if (Array.isArray(type)) {
    if (type[0] && type[0].lang) return getTypeHtml(type[0].value);
    return type.map(getTypeHtml).filter(isPresent).join(' | ');
  }
  return getValue(type.specName) || escapeHtml(getValue(type.name) || '');
}

function getPackageUid(model) {
  var parent = model.parent;
  if (typeof parent === 'string') return parent;
  var value = getValue(parent);
  if (value && value.uid) return value.uid;
  return model.uid.slice(0, model.uid.lastIndexOf('.'));
}

function firstParagraph(html) {
  var match = typeof html === 'string' ? html.match(/^\s*<p[\s>][\s\S]*?<\/p>\s*/) : null;
  return match ? match[0] : html || '';
}

function isPresent(value) {
  return value;
}
