'use strict';

// Unity プロジェクトのルート検出、.meta からの guid 読み取り、アセットの種類判定。VSCode API には依存しない。

const fs = require('fs');
const path = require('path');

const META_GUID_PATTERN = /^guid: ([0-9a-fA-F]{32})/m;

/**
 * 使用箇所の種類。表示順もこの順にする。icon は VSCode の Codicon 名
 */
const ASSET_KINDS = [
  { id: 'prefab', label: 'Prefab', icon: 'package' },
  { id: 'scene', label: 'シーン', icon: 'globe' },
  { id: 'asset', label: 'アセット', icon: 'file' },
  { id: 'controller', label: 'AnimatorController', icon: 'type-hierarchy' },
];

/**
 * フォルダが Unity プロジェクトのルート（Assets/ と ProjectSettings/ProjectVersion.txt がある）か
 */
function isUnityProjectRoot(folderPath) {
  return fs.existsSync(path.join(folderPath, 'ProjectSettings', 'ProjectVersion.txt'))
    && fs.existsSync(path.join(folderPath, 'Assets'));
}

/**
 * 渡したフォルダとその直下のフォルダから Unity プロジェクトのルートを探す。見つからなければ空配列
 */
function findUnityProjects(folderPaths) {
  const roots = new Set();
  for (const folderPath of folderPaths) {
    if (isUnityProjectRoot(folderPath)) {
      roots.add(path.resolve(folderPath));
      continue;
    }
    let entries;
    try {
      entries = fs.readdirSync(folderPath, { withFileTypes: true });
    } catch {
      continue;
    }
    for (const entry of entries) {
      const childPath = path.join(folderPath, entry.name);
      if (entry.isDirectory() && isUnityProjectRoot(childPath)) {
        roots.add(path.resolve(childPath));
      }
    }
  }
  return [...roots];
}

/**
 * .meta の中身から guid を取り出す。無ければ null
 */
function parseMetaGuid(metaText) {
  const match = META_GUID_PATTERN.exec(metaText);
  return match ? match[1].toLowerCase() : null;
}

/**
 * ファイルの隣の .meta から guid を読む。.meta が無い・読めないときは null
 */
function readGuidOfFile(filePath) {
  try {
    return parseMetaGuid(fs.readFileSync(filePath + '.meta', 'utf8'));
  } catch {
    return null;
  }
}

/**
 * アセットのパス（拡張子）から使用箇所の種類 ID を返す
 */
function kindOfAsset(assetPath) {
  const extension = path.extname(assetPath).toLowerCase();
  if (extension === '.prefab') {
    return 'prefab';
  }
  if (extension === '.unity') {
    return 'scene';
  }
  if (extension === '.controller') {
    return 'controller';
  }
  return 'asset';
}

/**
 * プロジェクトルートからの相対パスを「/」区切りで返す
 */
function toProjectRelative(projectRoot, filePath) {
  return path.relative(projectRoot, filePath).split(path.sep).join('/');
}

module.exports = {
  ASSET_KINDS,
  findUnityProjects,
  isUnityProjectRoot,
  parseMetaGuid,
  readGuidOfFile,
  kindOfAsset,
  toProjectRelative,
};
