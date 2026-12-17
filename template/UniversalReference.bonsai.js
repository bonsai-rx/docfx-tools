var { getJumplist, getDetails, formatDetails, getMembers, getValue } = require('./UniversalReference.helpers.js');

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
      details: getDetails({
        'Namespace': operator.namespace,
        'Category': operator.category,
        'Package': operator.package,
        'Default property': { code: operator.defaultProperty },
        'Visualizer': { code: operator.visualizer }
      }),
      tables: [
        getJumplist('properties', 'Properties', 2, members.filter(function (member) { return member.bonsai.property; }), getPropertyTerm, getPropertyDescription, ''),
        getOverloadTable(operator, members.filter(function (member) { return member.bonsai.overload; }))
      ].filter(function (table) { return table; }),
      conceptualHeading: 'Usage',
      conceptualFirst: true
    };
    model.children = [];
  }
  return model;
}

var parameterCounts = ['no parameters', 'one parameter', 'two parameters'];

function getOverloadTable(operator, overloads) {
  if (overloads.length > 0) {
    var sequences = overloads.every(function (item) { return item.bonsai.overload.sequence; });
    return getJumplist('overloads', 'Overloads', 2, overloads, function (item) {
      var overload = item.bonsai.overload;
      return { html: formatTypeCode(formatSignature(overload) + ': ' + getTypeLink(overload.returns)) };
    }, function (item) {
      return { html: item.summary };
    }, sequences ? 'Each parameter is a sequence of the type shown, and each overload returns a sequence of the type shown.' : '');
  }
  if (operator.arity) {
    return {
      id: 'parameters',
      heading: 'Parameters',
      level: 2,
      details: [],
      intro: 'The operator has ' + formatArity(operator.arity.minimum, operator.arity.maximum)
        + '. The type of the return value is determined when the workflow is built.',
      columns: [],
      rows: []
    };
  }
  return null;
}

function formatSignature(overload) {
  var parameters = (overload.parameters || []).map(function (parameter) {
    return (parameter.params ? 'params ' : '') + getTypeLink(parameter.type);
  });
  return formatName(overload.name) + '(' + parameters.join(', ') + ')';
}

function formatName(name) {
  return '<span class="signature-name">' + name + '</span>';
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
    'Category': property.category
  })) };
}

function formatRange(range) {
  if (!range) return '';
  if (!range.maximum) return 'At least ' + range.minimum;
  if (!range.minimum) return 'At most ' + range.maximum;
  return range.minimum + ' to ' + range.maximum;
}

function formatTypeCode(html) {
  if (!html) return '';
  var parts = html.replace(/\((?!\))/g, '(\u0001').replace(/([,:]) /g, '$1\u0002').split(/([\u0001\u0002])/);
  return '<code class="signature">' + parts.map(function (part) {
    if (part === '\u0001') return '<wbr>';
    if (part === '\u0002') return ' ';
    return part ? '<span class="text-nowrap">' + part + '</span>' : '';
  }).join('') + '</code>';
}

function getTypeLink(type) {
  if (!type) return '';
  var name = type.uid ? '<xref uid="' + type.uid + '" text="' + type.name + '"/>'
    : type.typeParameter ? '<var>' + type.name + '</var>' : type.name;
  var typeArguments = (type.arguments || []).map(getTypeLink);
  return name + (typeArguments.length > 0 ? '&lt;' + typeArguments.join(', ') + '&gt;' : '') + (type.suffix || '');
}
