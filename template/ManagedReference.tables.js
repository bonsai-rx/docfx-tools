var common = require('./common.js');
var { getJumplist, getTable, getSection, getDetails, formatTypeCode, formatName, formatCodeReferences, getValue, escapeHtml } = require('./UniversalReference.helpers.js');

var typeKinds = ['class', 'struct', 'interface', 'enum', 'delegate'];
var memberKinds = ['constructor', 'field', 'property', 'method', 'event', 'operator'];
var implicitBases = ['System.Object', 'System.ValueType', 'System.Enum', 'System.MulticastDelegate'];
var sections = {
  inConstructor: 'Constructors',
  inField: 'Fields',
  inProperty: 'Properties',
  inMethod: 'Methods',
  inEvent: 'Events',
  inOperator: 'Operators',
  inEii: 'Explicit interface implementations',
  inClass: 'Classes',
  inStruct: 'Structs',
  inInterface: 'Interfaces',
  inEnum: 'Enums',
  inDelegate: 'Delegates'
};
var memberSections = { field: 'inField', property: 'inProperty', method: 'inMethod', event: 'inEvent', operator: 'inOperator' };
var valueHeadings = { property: 'Value', field: 'Value', event: 'Type' };
var modifierWords = ['public', 'protected', 'internal', 'private', 'static', 'abstract', 'virtual', 'override', 'sealed',
  'readonly', 'const', 'new', 'extern', 'unsafe', 'volatile', 'async', 'required', 'event', 'delegate', 'implicit', 'explicit'];

function getValueHeading(kind) {
  return Object.prototype.hasOwnProperty.call(valueHeadings, kind) ? valueHeadings[kind] : '';
}

exports.postTransform = function (model) {
  formatCodeReferences(model);
  var kind = (model.type || '').toLowerCase();
  var reference = null;
  if (kind === 'namespace') reference = getNamespaceReference(model);
  else if (typeKinds.indexOf(kind) >= 0) reference = getTypeReference(model, kind);
  else if (memberKinds.indexOf(kind) >= 0 && model._splitReference) reference = getMemberReference(model, kind);
  if (reference) {
    model.tableReference = reference;
    model.children = [];
  }
  return model;
}

function getNamespaceReference(model) {
  return {
    shortTitle: getValue(model.name),
    details: [],
    tables: [getSection('operators', 'Operators', 2, model.operators || '')].concat((model.children || []).map(function (group) {
      return getLinkList(group, [], formatTypeLink);
    })).filter(isPresent),
    conceptualFirst: true
  };
}

function getTypeReference(model, kind) {
  var name = getValue(model.name);
  var typeParameters = getTypeParameters(model.syntax);
  var linked = model._splitReference || (model.children || []).length === 0;
  var tables = kind === 'delegate'
    ? getSignatureSections(model, kind, typeParameters, 2)
    : [getJumplist('typeparameters', 'Type parameters', 2, (model.syntax && model.syntax.typeParameters) || [], function (parameter) {
      return { html: formatTypeCode(formatTypeParameter(parameter.id)) };
    }, getDescription, '')].concat((linked ? getMemberGroups(model) : model.children || []).map(function (group) {
      if (kind === 'enum' && group.typePropertyName === 'inField') return getValuesTable(group);
      return linked ? getLinkList(group, typeParameters, formatMemberLink) : getMemberList(group, typeParameters);
    }));
  return {
    shortTitle: stripTypeArguments(name),
    declaration: kind === 'delegate' ? '' : formatDeclaration(model, kind, name, typeParameters),
    codeDeclaration: kind === 'delegate' ? { language: 'csharp', code: getValue(model.syntax && model.syntax.content) } : null,
    headerDetails: getHeaderDetails(model),
    details: [],
    tables: tables.concat([
      getExtensionMethods(model),
      getSection('examples', 'Examples', 2, (model.example || []).join('')),
      getSeeAlso('seealso', 2, model)
    ]).filter(isPresent),
    conceptualFirst: true
  };
}

function getMemberReference(model, kind) {
  var overloads = [];
  (model.children || []).forEach(function (group) {
    (group.children || []).forEach(function (item) { overloads.push(item); });
  });
  if (!model.isCollection) overloads = [model];
  if (overloads.length === 0) return null;
  var nameWithType = getValue(model.nameWithType) || getValue(model.name);
  var typeParameters = getTypeArguments(nameWithType.slice(0, Math.max(nameWithType.lastIndexOf('.'), 0)));
  var shortTitle = stripTypeArguments(nameWithType);
  if (kind === 'constructor') {
    var typeName = shortTitle.replace(/\(.*$/, '');
    shortTitle = typeName.slice(0, Math.max(typeName.lastIndexOf('.'), 0)) + ' constructor';
  }
  var reference = {
    shortTitle: shortTitle,
    headerDetails: getHeaderDetails(model),
    details: [],
    tables: [],
    conceptualFirst: true
  };
  if (overloads.length === 1) {
    var item = overloads[0];
    var names = typeParameters.concat(getTypeParameters(item.syntax));
    reference.aliases = item === model ? [] : [{ id: item.id, uid: item.uid }];
    reference.codeDeclaration = { language: 'csharp', code: getValue(item.syntax && item.syntax.content) };
    reference.summary = item.summary || '';
    if (item !== model) reference.conceptual = (model.conceptual || '') + (item.conceptual || '');
    reference.tables = getSignatureSections(item, kind, names, 2);
  } else {
    reference.summary = '';
    overloads.forEach(function (item) {
      var names = typeParameters.concat(getTypeParameters(item.syntax));
      var section = getSection(item.id, getValue(item.name), 2,
        '<pre><code class="lang-csharp">' + escapeHtml(getValue(item.syntax && item.syntax.content)) + '</code></pre>'
        + (item.summary || '') + (item.conceptual || ''));
      section.sourceHref = item.sourceurl || '';
      reference.tables.push(section);
      reference.tables = reference.tables.concat(getSignatureSections(item, kind, names, 3));
    });
  }
  return reference;
}

function getHeaderDetails(model) {
  var namespace = model.namespace;
  return getDetails({
    'Namespace': namespace ? { html: namespace.uid ? '<xref uid="' + escapeHtml(namespace.uid) + '"/>' : escapeHtml(getValue(namespace.name)) } : '',
    'Package': (model.assemblies || []).join(', ')
  });
}

function getSignatureSections(item, kind, names, level) {
  var syntax = item.syntax || {};
  var id = item.id;
  var value = syntax['return'] || syntax.propertyValue || syntax.fieldValue || syntax.eventType;
  var hasValue = value && value.type && getTypeUid(value.type) !== 'System.Void';
  return [
    getJumplist(id + '_typeparameters', 'Type parameters', level, syntax.typeParameters || [], function (parameter) {
      return { html: formatTypeCode(formatTypeParameter(parameter.id)) };
    }, getDescription, ''),
    getJumplist(id + '_parameters', 'Parameters', level, syntax.parameters || [], function (parameter) {
      return { html: formatTypeCode(getTypeHtml(parameter.type, names) + ' ' + formatName(escapeHtml(parameter.id))) };
    }, getDescription, ''),
    hasValue && kind !== 'constructor' ? getJumplist(id + '_returns', getValueHeading(kind) || 'Returns', level, [value], function (entry) {
      return { html: formatTypeCode(getTypeHtml(entry.type, names)) };
    }, getDescription, '') : null,
    getJumplist(id + '_exceptions', 'Exceptions', level, item.exceptions || [], function (exception) {
      return { html: formatTypeCode(getTypeHtml(exception.type, names)) };
    }, getDescription, ''),
    getSection(id + '_remarks', 'Remarks', level, kind === 'delegate' ? '' : item.remarks),
    kind === 'delegate' ? null : getSection(id + '_examples', 'Examples', level, (item.example || []).join('')),
    kind === 'delegate' ? null : getSeeAlso(id + '_seealso', level, item)
  ].filter(isPresent);
}

function getSeeAlso(id, level, item) {
  return getSection(id, 'See also', level, (item.seealso || []).map(function (entry) {
    return '<div>' + (entry.isCref ? getValue(entry.type && entry.type.specName) : entry.url || '') + '</div>';
  }).join(''));
}

function getExtensionMethods(model) {
  var entries = (model.extensionMethods || []).map(function (method) { return { method: method }; });
  return getJumplist('extensionmethods', 'Extension methods', 2, entries, function (entry) {
    var uid = entry.method.definition || entry.method.uid;
    return { html: '<code class="signature"><xref uid="' + escapeHtml(uid) + '" altProperty="fullName" displayProperty="nameWithType"/></code>' };
  }, function (entry) {
    return { html: entry.method.summary || '' };
  }, '');
}

function getMemberGroups(model) {
  var order = Object.keys(sections);
  var shortName = stripTypeArguments(getValue(model.name));
  var groups = (model.children || []).map(function (group) {
    return { id: group.id, typePropertyName: group.typePropertyName, children: group.children || [], inherited: [] };
  });
  (model.inheritedMembers || []).forEach(function (member) {
    var base = getDeclaringType(member);
    if (/^(System|Microsoft)\./.test(base)) return;
    var typePropertyName = memberSections[getInheritedKind(member)];
    var group = groups.filter(function (candidate) { return candidate.typePropertyName === typePropertyName; })[0];
    if (!group) {
      group = { id: sections[typePropertyName].toLowerCase(), typePropertyName: typePropertyName, children: [], inherited: [] };
      groups.push(group);
    }
    group.inherited.push({
      uid: member.definition || member.uid,
      name: member.name,
      summary: appendInheritedFrom(member.summary || '', base, shortName)
    });
  });
  groups.forEach(function (group) {
    group.children = mergeByName(group.children, group.inherited.sort(function (left, right) {
      return compareNames(getValue(left.name), getValue(right.name));
    }));
  });
  return groups.sort(function (left, right) {
    return order.indexOf(left.typePropertyName) - order.indexOf(right.typePropertyName);
  });
}

function getDeclaringType(member) {
  if (!member.definition) return getTypeUid(member.parent || '');
  var name = member.definition.replace(/\(.*$/, '');
  return name.slice(0, name.lastIndexOf('.'));
}

function getInheritedKind(member) {
  var kind = (member.type || '').toLowerCase();
  if (Object.prototype.hasOwnProperty.call(memberSections, kind)) return kind;
  var name = getValue(member.name);
  return name.indexOf('(') >= 0 && name.indexOf('this[') !== 0 ? 'method' : 'property';
}

function appendInheritedFrom(summary, base, shortName) {
  var baseName = base.slice(base.lastIndexOf('.') + 1).replace(/`\d+$/, '');
  var link = baseName === shortName ? formatQualifiedLink(base) : '<xref uid="' + escapeHtml(base) + '"/>';
  var note = '(Inherited from <code>' + link + '</code>)';
  var end = summary.lastIndexOf('</p>');
  if (end < 0) return summary + '<p>' + note + '</p>';
  return summary.slice(0, end).replace(/\s+$/, '') + ' ' + note + summary.slice(end);
}

function mergeByName(declared, inherited) {
  var merged = [];
  var next = 0;
  declared.forEach(function (item) {
    while (next < inherited.length && compareNames(getValue(inherited[next].name), getValue(item.name)) < 0) {
      merged.push(inherited[next++]);
    }
    merged.push(item);
  });
  return merged.concat(inherited.slice(next));
}

function compareNames(left, right) {
  var a = left.toLowerCase();
  var b = right.toLowerCase();
  if (a !== b) return a < b ? -1 : 1;
  return left < right ? -1 : left > right ? 1 : 0;
}

function getDescription(entry) {
  return { html: entry.description || '' };
}

function getLinkList(group, typeParameters, formatLink) {
  var heading = sections[group.typePropertyName];
  if (!heading) return null;
  var entries = (group.children || []).map(function (item) { return { item: item }; });
  return getJumplist(group.id, heading, 2, entries, function (entry) {
    return { html: '<code class="signature">' + formatLink(entry.item, typeParameters) + '</code>' };
  }, function (entry) {
    return { html: entry.item.summary || '' };
  }, '');
}

function formatTypeLink(item) {
  var name = getValue(item.name);
  var typeArguments = getTypeArguments(name);
  return formatLinkedName(item.uid, stripTypeArguments(name))
    + (typeArguments.length > 0 ? '&lt;' + typeArguments.map(formatTypeParameter).join(', ') + '&gt;' : '');
}

function formatMemberLink(item) {
  return formatLinkedName(item.uid, getValue(item.name));
}

function formatLinkedName(uid, text) {
  return '<span class="signature-name"><xref uid="' + escapeHtml(uid) + '" text="' + escapeHtml(text) + '"/></span>';
}

function getTypeParameters(syntax) {
  return ((syntax && syntax.typeParameters) || []).map(function (parameter) { return parameter.id; });
}

function getTypeArguments(name) {
  var start = name.indexOf('<');
  if (start < 0) return [];
  return name.slice(start + 1, name.lastIndexOf('>')).split(',').map(function (argument) { return argument.trim(); });
}

function stripTypeArguments(name) {
  var stripped = name;
  while (/<[^<>]*>/.test(stripped)) stripped = stripped.replace(/<[^<>]*>/g, '');
  return stripped;
}

function getDeclarationText(syntax) {
  return getValue(syntax && syntax.content).split('\n').map(function (line) { return line.trim(); })
    .filter(function (line) { return line && line.charAt(0) !== '['; }).join(' ');
}

function formatDeclaration(model, kind, name, typeParameters) {
  var content = getDeclarationText(model.syntax);
  var inheritance = Array.isArray(model.inheritance) ? model.inheritance : [];
  var direct = inheritance[inheritance.length - 1];
  var shortName = stripTypeArguments(name);
  var bases = (direct && implicitBases.indexOf(direct.uid) < 0 ? [direct] : [])
    .concat((Array.isArray(model.implements) ? model.implements : []).filter(function (type) {
      return getTypeUid(type).indexOf('System.Runtime.InteropServices._') !== 0;
    }))
    .map(function (type) {
      return isNamesake(type, shortName) ? formatQualifiedLink(type.uid) : getTypeHtml(type, typeParameters);
    });
  var where = content.indexOf(' where ') >= 0 ? content.slice(content.indexOf(' where ')) : '';
  var words = content.split(/\s+/);
  var modifiers = [];
  for (var i = 0; i < words.length && modifierWords.indexOf(words[i]) >= 0; i++) {
    if (words[i] === 'abstract' || words[i] === 'sealed' || words[i] === 'static') modifiers.push(words[i] + ' ');
  }
  return formatTypeCode(modifiers.join('') + kind + ' ' + formatName(escapeHtml(stripTypeArguments(name)))
    + (typeParameters.length > 0 ? '&lt;' + typeParameters.map(formatTypeParameter).join(', ') + '&gt;' : '')
    + (bases.length > 0 ? ' : ' + bases.join(', ') : '')
    + formatTypeParameterText(escapeHtml(where), typeParameters));
}

function isNamesake(type, shortName) {
  return typeof type !== 'string' && !!type.uid && stripTypeArguments(getValue(type.name)) === shortName;
}

function formatQualifiedLink(uid) {
  return '<xref uid="' + escapeHtml(uid) + '" text="' + escapeHtml(uid.replace(/`\d+$/, '')) + '"/>';
}

function formatSignature(kind, item, names) {
  var syntax = item.syntax || {};
  var content = getDeclarationText(syntax);
  var displayName = getValue(item.name);
  var words = content.split(/\s+/);
  var modifiers = [];
  for (var i = 0; i < words.length && modifierWords.indexOf(words[i]) >= 0; i++) {
    if (words[i] !== 'public' && displayName.indexOf(words[i] + ' ') !== 0) modifiers.push(words[i]);
  }
  var nameEnd = displayName.search(/[(\[]/);
  var name = formatName(formatTypeParameterText(escapeHtml(nameEnd >= 0 ? displayName.slice(0, nameEnd) : displayName), names));
  var value = syntax['return'] || syntax.propertyValue || syntax.fieldValue || syntax.eventType;
  var type = value && value.type ? getTypeHtml(value.type, names) : '';
  var parameters = formatParameters(item, content, names);
  var declaration;
  if (kind === 'property') {
    var accessors = content.indexOf('{') >= 0 ? ' ' + escapeHtml(content.slice(content.indexOf('{'))) : '';
    declaration = type + ' ' + name + (displayName.indexOf('[') >= 0 ? '[' + parameters + ']' : '') + accessors;
  } else if (kind === 'field' || kind === 'event') {
    var assignment = content.indexOf(' = ') >= 0 ? ' ' + escapeHtml(content.slice(content.indexOf(' = ') + 1)) : '';
    declaration = type + ' ' + name + assignment;
  } else if (kind === 'constructor' || /^(implicit|explicit) /.test(displayName)) {
    declaration = name + '(' + parameters + ')';
  } else {
    var where = content.indexOf(' where ') >= 0 ? content.slice(content.indexOf(' where ')) : '';
    declaration = (type || 'void') + ' ' + name + '(' + parameters + ')' + formatTypeParameterText(escapeHtml(where), names);
  }
  return (modifiers.length > 0 ? modifiers.join(' ') + ' ' : '') + declaration;
}

function formatParameters(item, content, names) {
  return ((item.syntax && item.syntax.parameters) || []).map(function (parameter, index) {
    var match = new RegExp('\\b(params|ref|out|in)\\s+[^,(]*?\\b' + parameter.id.replace(/[^\w]/g, '\\$&') + '\\b').exec(content);
    var keyword = (index === 0 && item.isExtensionMethod ? 'this ' : '') + (match ? match[1] + ' ' : '');
    return keyword + getTypeHtml(parameter.type, names) + ' ' + escapeHtml(parameter.id);
  }).join(', ');
}

function formatTypeParameterText(html, typeParameters) {
  return html.split(/(<[^>]+>)/).map(function (part) {
    if (part.charAt(0) === '<') return part;
    return part.replace(/\b\w+\b/g, function (word) {
      return typeParameters.indexOf(word) >= 0 ? formatTypeParameter(word) : word;
    });
  }).join('');
}

function getTypeUid(type) {
  return typeof type === 'string' ? type : type.uid;
}

function getTypeHtml(type, typeParameters) {
  if (typeof type === 'string') {
    var match = /^\{(.+)\}$/.exec(type);
    return match ? formatTypeParameter(match[1]) : '<xref uid="' + escapeHtml(type) + '"/>';
  }
  return formatTypeParameterText(getValue(type.specName), typeParameters)
    .replace(/<xref uid="\{([^}"]+)\}"[^>]*\/>/g, function (match, name) {
      return formatTypeParameter(name);
    });
}

function formatTypeParameter(name) {
  return '<var>' + escapeHtml(name) + '</var>';
}

function getMemberList(group, typeParameters) {
  var heading = sections[group.typePropertyName];
  if (!heading) return null;
  var kind = group.typePropertyName.slice(2).toLowerCase();
  var items = group.children || [];
  var table = getJumplist(group.id, heading, 2, items, function (item) {
    return { html: formatTypeCode(formatSignature(kind, item, typeParameters.concat(getTypeParameters(item.syntax)))) };
  }, function (item) {
    return { html: item.summary || '' };
  }, '');
  if (!table) return null;
  var overloads = [];
  items.forEach(function (item, index) {
    var overload = item.overload && item.overload.uid;
    if (overload && overloads.indexOf(overload) < 0) {
      overloads.push(overload);
      table.jumplist[index].anchors = [{ id: common.getHtmlId(overload), uid: overload }];
    }
  });
  return table;
}

function getValuesTable(group) {
  return getTable(group.id, 'Values', 2, group.children || [], [
    { header: 'Name', cell: function (item) { return { code: getValue(item.name) }; } },
    { header: 'Value', cell: function (item) { return getValue(item.syntax.content).replace(/^.*=\s*/, ''); } },
    { header: 'Description', cell: function (item) { return { html: (item.summary || '') + (item.remarks || '') }; } }
  ], '');
}

function isPresent(value) {
  return value;
}
