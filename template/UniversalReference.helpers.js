var common = require('./common.js');

exports.getTable = function (id, heading, level, items, columns, intro) {
  if (items.length === 0) return null;
  var cells = items.map(function (item) {
    return columns.map(function (column) { return toHtml(column.cell(item)); });
  });
  var used = columns.map(function (column, index) {
    return cells.some(function (row) { return row[index] !== ''; });
  });
  return {
    id: id,
    heading: heading,
    level: level,
    details: [],
    intro: intro,
    columns: columns.filter(function (column, index) { return used[index]; }).map(function (column) {
      return { header: column.header };
    }),
    rows: items.map(function (item, row) {
      return {
        id: item.uid ? common.getHtmlId(item.uid) : '',
        uid: item.uid || '',
        cells: cells[row].filter(function (cell, index) { return used[index]; }).map(function (cell) {
          return { html: cell };
        })
      };
    })
  };
}

exports.getJumplist = function (id, heading, level, items, term, description, intro) {
  if (items.length === 0) return null;
  return {
    id: id,
    heading: heading,
    level: level,
    details: [],
    intro: intro,
    columns: [],
    rows: [],
    jumplist: items.map(function (item) {
      return {
        id: item.uid ? common.getHtmlId(item.uid) : '',
        uid: item.uid || '',
        term: toHtml(term(item)),
        description: toHtml(description(item))
      };
    })
  };
}

exports.formatDetails = function (details) {
  if (details.length === 0) return '';
  return '<div class="text-secondary d-flex flex-wrap column-gap-4">' + details.map(function (detail) {
    return '<dl><div><dt>' + exports.escapeHtml(detail.term) + '</dt><dd>' + detail.description + '</dd></div></dl>';
  }).join('') + '</div>';
}

exports.getDetails = function (details) {
  return Object.keys(details).map(function (term) {
    return { term: term, description: toHtml(details[term]) };
  }).filter(function (detail) { return detail.description; });
}

exports.getMembers = function (model) {
  var children = model.children || [];
  if (children[0] && children[0].lang && children[0].value) {
    children = children[0].value;
  }
  return children.filter(function (child) { return getParentUid(child) === model.uid; });
}

exports.getValue = function (values) {
  if (!Array.isArray(values)) return values || '';
  return values.length > 0 ? values[0].value : '';
}

exports.escapeHtml = function (text) {
  return String(text)
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;');
}

function toHtml(value) {
  if (isEmpty(value)) return '';
  if (typeof value === 'object') {
    if ('html' in value) return value.html || '';
    if ('code' in value) return isEmpty(value.code) ? '' : '<code>' + exports.escapeHtml(value.code) + '</code>';
  }
  return exports.escapeHtml(String(value));
}

function isEmpty(value) {
  return value === undefined || value === null || value === '';
}

function getParentUid(item) {
  var parent = item.parent;
  if (Array.isArray(parent)) {
    parent = parent.length > 0 ? parent[0].value : null;
  }
  if (parent && typeof parent === 'object') {
    parent = parent.uid;
  }
  return parent || '';
}
