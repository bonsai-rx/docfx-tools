var { getJumplist, getDetails, formatDetails, formatTypeCode, formatName, formatCodeReferences, getMembers, getValue, escapeHtml } = require('./UniversalReference.helpers.js');

var keywordTypes = {
  bool: 'System.Boolean', byte: 'System.Byte', sbyte: 'System.SByte', short: 'System.Int16', ushort: 'System.UInt16',
  int: 'System.Int32', uint: 'System.UInt32', long: 'System.Int64', ulong: 'System.UInt64', float: 'System.Single',
  double: 'System.Double', decimal: 'System.Decimal', char: 'System.Char', string: 'System.String', object: 'System.Object'
};

exports.preTransform = function (model) {
  var operator = model.bonsai && model.bonsai.operator;
  if (operator) {
    var members = getMembers(model).filter(function (member) { return member.bonsai; });
    model.title = getValue(model.name);
    model.tableReference = {
      node: operator.workflow ? {
        image: operator.workflow.replace(/\.bonsai$/, '.svg'),
        workflow: operator.workflow,
        label: 'Copy the ' + model.title + ' operator'
      } : null,
      shortTitle: operator.typeParameters ? operator.name : '',
      declaration: formatDeclaration(operator),
      headerDetails: getDetails({
        'Namespace': { html: operator.namespace ? '<xref uid="' + operator.namespace + '"/>' : '' },
        'Package': operator.package,
        'Category': operator.category
      }),
      details: getDetails({
        'Default property': { code: operator.defaultProperty },
        'Visualizer': { code: operator.visualizer }
      }),
      tables: [
        getTypeParameterList(model),
        getJumplist('properties', 'Properties', 2, members.filter(function (member) { return member.bonsai.property; }), getPropertyTerm, getPropertyDescription, ''),
        getOverloadTable(model.uid, operator, getOverloads(model, members))
      ].filter(function (table) { return table; }),
      conceptualHeading: 'Usage',
      conceptualFirst: true
    };
    model.children = [];
    formatCodeReferences(model);
  }
  return model;
}

var parameterCounts = ['no parameters', 'one parameter', 'two parameters'];

function getOverloads(model, members) {
  var overloads = members.filter(function (member) { return member.bonsai.overload; });
  return overloads.length > 0 ? overloads : getDeclaredOverloads(model);
}

function getDeclaredOverloads(model) {
  var declared = model.overloads;
  if (Array.isArray(declared) && declared[0] && declared[0].lang) declared = declared[0].value;
  if (!Array.isArray(declared)) return [];
  return declared.map(function (entry) {
    var typeParameters = (entry.typeParameters || []).map(function (parameter) {
      return typeof parameter === 'string' ? { id: parameter } : parameter;
    });
    return {
      uid: '',
      summary: entry.summary ? '<p>' + escapeHtml(entry.summary) + '</p>' : '',
      syntax: {
        typeParameters: typeParameters.map(function (parameter) {
          return { id: parameter.id, description: parameter.description ? '<p>' + escapeHtml(parameter.description) + '</p>' : '' };
        })
      },
      bonsai: { overload: parseSignature(String(entry.signature || ''), typeParameters.map(function (parameter) { return parameter.id; })) }
    };
  });
}

function parseSignature(text, typeParameters) {
  var tokens = text.match(/->|new\(\)|\[\]|[A-Za-z_][\w.]*|[<>(),:?]/g) || [];
  var position = 0;
  var peek = function () { return tokens[position]; };
  var next = function () { return tokens[position++]; };
  var expect = function (token) {
    if (next() !== token) throw new Error('Invalid overload signature "' + text + '": expected "' + token + '".');
  };
  var list = function (item, end) {
    var items = [];
    if (peek() === end) return items;
    items.push(item());
    while (peek() === ',') {
      next();
      items.push(item());
    }
    return items;
  };
  var type = function () {
    var name = next();
    if (!name || !/^[A-Za-z_]/.test(name)) throw new Error('Invalid overload signature "' + text + '": expected a type.');
    var typeArguments = [];
    if (peek() === '<') {
      next();
      typeArguments = list(type, '>');
      expect('>');
    }
    var suffix = '';
    while (peek() === '[]' || peek() === '?') suffix += next();
    var reference = { name: name };
    if (typeParameters.indexOf(name) >= 0) reference.typeParameter = true;
    else if (Object.prototype.hasOwnProperty.call(keywordTypes, name)) reference.uid = keywordTypes[name];
    else if (name.indexOf('.') >= 0) {
      reference.name = name.slice(name.lastIndexOf('.') + 1);
      reference.uid = name + (typeArguments.length > 0 ? '`' + typeArguments.length : '');
    }
    if (typeArguments.length > 0) reference.arguments = typeArguments;
    if (suffix) reference.suffix = suffix;
    return reference;
  };
  var name = next();
  expect('(');
  var parameters = list(function () { return { type: type() }; }, ')');
  expect(')');
  expect('->');
  var returns = type();
  var constraints = [];
  while (peek() === 'where') {
    next();
    var typeParameter = next();
    expect(':');
    constraints.push({
      typeParameter: typeParameter,
      constraints: list(function () {
        var keyword = peek();
        if (keyword === 'class' || keyword === 'struct' || keyword === 'new()') return { name: next() };
        return type();
      }, '')
    });
  }
  if (position < tokens.length) throw new Error('Invalid overload signature "' + text + '": unexpected "' + peek() + '".');
  return { name: name, sequence: true, parameters: parameters, returns: returns, constraints: constraints };
}

function getOverloadTable(uid, operator, overloads) {
  if (overloads.length > 0) {
    var sequences = overloads.every(function (item) { return item.bonsai.overload.sequence; });
    return getJumplist('overloads', 'Overloads', 2, overloads, function (item) {
      var overload = item.bonsai.overload;
      return { html: formatTypeCode(formatSignature(overload) + ' -&gt; ' + getTypeLink(overload.returns) + formatConstraints(overload.constraints)) };
    }, function (item) {
      return { html: (item.summary || '') + formatTypeParameters(getTypeParameters(item)) };
    }, sequences ? 'Each overload maps sequences of the types left of <code>-&gt;</code> to a sequence of the type on the right.' : '');
  }
  if (operator.builder) {
    return {
      id: 'overloads',
      heading: 'Overloads',
      level: 2,
      details: [],
      intro: operator.subject ? formatSubjectIntro(uid, operator) : formatBuilderIntro(operator),
      sectionHtml: '',
      columns: [],
      rows: []
    };
  }
  return null;
}

function getTypeParameterList(model) {
  return getJumplist('typeparameters', 'Type parameters', 2, getTypeParameters(model), function (parameter) {
    return { html: formatTypeCode('<var>' + parameter.id + '</var>') };
  }, function (parameter) {
    return { html: parameter.description || '' };
  }, '');
}

function getTypeParameters(item) {
  var syntax = getValue(item.syntax);
  return (syntax && syntax.typeParameters) || [];
}

function formatTypeParameters(parameters) {
  if (parameters.length === 0) return '';
  return '<dl class="jumplist">' + parameters.map(function (parameter) {
    return '<dt>' + formatTypeCode('<var>' + parameter.id + '</var>') + '</dt><dd>' + (parameter.description || '') + '</dd>';
  }).join('') + '</dl>';
}

function formatSubjectIntro(uid, operator) {
  var name = '<code><xref uid="' + uid + '.Name" text="Name"/></code>';
  switch (operator.subject) {
    case 'declaration':
      return 'The operator declares a subject with the name given in ' + name
        + ' and the element type of the source sequence, passes every value to it, and returns the sequence unchanged.';
    case 'typedDeclaration':
      return 'The operator declares a subject with the name given in ' + name + ' and the element type '
        + '<code class="signature"><var>' + (operator.typeParameters || ['T'])[0] + '</var></code>'
        + ', and returns a sequence of the values passed to it.';
    case 'subscribe':
      return 'The operator returns a sequence of the values passed to the subject with the name given in ' + name + '.';
    case 'multicast':
      return 'The operator passes every value of the source sequence to the subject with the name given in ' + name
        + ', and returns the sequence unchanged.';
  }
  return formatBuilderIntro(operator);
}

function formatBuilderIntro(operator) {
  var arity = operator.arity;
  var source = operator.nested ? 'the workflow it encapsulates' : 'the values of its properties';
  var errors = ' Any errors are reported when the workflow is built.';
  if (arity && arity.maximum === 0) {
    return 'The operator logic is built from ' + source + '.' + errors;
  }
  var parameters = arity && arity.minimum === 1 && arity.maximum === 1
    ? 'the type of its single parameter'
    : 'the types of its parameters';
  var count = arity && arity.maximum > 1 ? 'The operator has ' + formatArity(arity.minimum, arity.maximum) + '. ' : '';
  return count + 'The operator logic is built from '
    + (operator.nested ? source + ' and ' + parameters : parameters + ' and ' + source) + '.' + errors;
}

function formatDeclaration(operator) {
  var typeParameters = (operator.typeParameters || []).map(function (name) { return '<var>' + name + '</var>'; });
  var bases = (operator['base'] ? [operator['base']] : []).concat(operator.interfaces || []).map(function (type) {
    return getTypeLink(type.name === operator.name && type.uid ? qualifyType(type) : type);
  });
  var modifiers = (operator['abstract'] ? 'abstract ' : '') + (operator['sealed'] ? 'sealed ' : '');
  return formatTypeCode(modifiers + 'class ' + formatName(operator.name)
    + (typeParameters.length > 0 ? '&lt;' + typeParameters.join(', ') + '&gt;' : '')
    + (bases.length > 0 ? ' : ' + bases.join(', ') : '')
    + formatConstraints(operator.constraints));
}

function qualifyType(type) {
  return { name: type.uid.replace(/`\d+$/, ''), uid: type.uid, arguments: type.arguments, suffix: type.suffix };
}

function formatConstraints(constraints) {
  return (constraints || []).map(function (constraint) {
    return ' where <var>' + constraint.typeParameter + '</var> : ' + constraint.constraints.map(getTypeLink).join(', ');
  }).join('');
}

function formatSignature(overload) {
  var parameters = (overload.parameters || []).map(function (parameter) {
    return (parameter.params ? 'params ' : '') + getTypeLink(parameter.type);
  });
  return formatName(overload.name) + '(' + parameters.join(', ') + ')';
}

function formatArity(minimum, maximum) {
  var count = function (value) { return parameterCounts[value] || value + ' parameters'; };
  if (minimum === maximum) return count(minimum);
  return 'between ' + minimum + ' and ' + count(maximum);
}

function getPropertyTerm(item) {
  return { html: formatTypeCode(formatName(getValue(item.name)) + ': ' + getTypeLink(item.bonsai.property.type)) };
}

function getPropertyDescription(item) {
  var property = item.bonsai.property;
  return { html: (item.summary || '') + formatDetails(getDetails({
    'Default': { code: property['default'] },
    'Range': formatRange(property.range),
    'Editor': { html: property.editor ? '<code class="signature">' + getTypeLink(property.editor) + '</code>' : '' },
    'Converter': { html: property.converter ? '<code class="signature">' + getTypeLink(property.converter) + '</code>' : '' }
  })) };
}

function formatRange(range) {
  if (!range) return '';
  if (!range.maximum) return 'At least ' + range.minimum;
  if (!range.minimum) return 'At most ' + range.maximum;
  return range.minimum + ' to ' + range.maximum;
}

function getTypeLink(type) {
  if (!type) return '';
  var name = type.uid ? '<xref uid="' + type.uid + '" text="' + type.name + '"/>'
    : type.typeParameter ? '<var>' + type.name + '</var>' : type.name;
  var typeArguments = (type.arguments || []).map(getTypeLink);
  return name + (typeArguments.length > 0 ? '&lt;' + typeArguments.join(', ') + '&gt;' : '') + (type.suffix || '');
}
