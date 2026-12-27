'use strict'

// All public text comes from this file. Never echo issue content or fetch attachments.
const marker = '<!-- slb-issue-triage:v1 -->'
const docs = 'https://github.com/Wcraft233/steam-lan-bridge/blob/main/docs/'
const catalog = require('../../compatibility/v2/games.json').games
const categories = [
  ['联机', '联机故障', '故障阶段', /联机|建房|客机|房主|丢包|断线|不同步|multiplayer|desync|disconnect/i],
  ['兼容性', '游戏兼容性', '兼容性结论', /兼容|适配|compatibility|unsupported game/i],
  ['程序', '管理器与安装', '出错环节', /管理器|安装|更新|崩溃|闪退|启动|界面|installer|updat|crash|launcher/i],
  ['建议', '功能建议', '期望的行为', /建议|希望|能否|功能请求|feature request|enhancement/i],
  ['文档', '文档与翻译', '反馈内容', /文档|翻译|译文|说明书|readme|translation|documentation/i]
]
const labels = Object.fromEntries(categories.map(([, name]) => [name, '1d76db']))
Object.assign(labels, {
  'Steam P2P': '34495e', 'EOS P2P': '6046ae', 'Photon PUN': '087e8b',
  '多人同步': '006b75', '更新': '0e8a16', '安装方式': '0e8a16', '界面': '0e8a16',
  '诊断': '006b75', '待补充': 'fbca04', '待分类': 'ededed'
})

function fieldsOf(body) {
  const fields = new Map()
  for (const part of body.replace(/\r/g, '').split(/^### +/m).slice(1)) {
    const [name, ...lines] = part.split('\n')
    const value = lines.join('\n').trim()
    fields.set(name.trim(), /^(?:_No response_|None|_No response provided_)$/i.test(value) ? '' : value)
  }
  return fields
}

function analyze({ title, body }, games = catalog) {
  body = (body || '').replace(/<!--[\s\S]*?-->/g, '').replace(/https?:\/\/\S+/g, '[链接]')
  const fields = fieldsOf(body)
  const get = name => fields.get(name) || ''
  // Skip field headings such as "Steam AppID" and avoid guessing from code blocks.
  const text = (title + '\n' + (fields.size ? [...fields.values()].join('\n') : body)).replace(/```[\s\S]*?```/g, '')
  const category = categories.find(([, , key]) => fields.has(key)) ||
    categories.find(([prefix]) => title.startsWith('[' + prefix + ']')) ||
    categories.find(([, , , pattern]) => pattern.test(title)) ||
    categories.find(([, , , pattern]) => pattern.test(text))
  const name = category?.[1] || '待分类'
  const tags = [name]
  const advice = [], missing = []
  let guide = 'GUI.md'
  if (name === '联机故障' || name === '游戏兼容性') {
    const game = get('游戏名称或 Steam AppID')
    const appId = text.match(/app\s*id\s*[:：#]?\s*(\d{1,10})\b/i)?.[1] ||
      game.match(/^\d{1,10}$/)?.[0] || game.match(/[（(](\d{1,10})[)）]/)?.[1]
    const profile = appId && games.find(g => g.appId === appId)
    if (profile?.suitability?.status === 'incompatible') {
      advice.push(profile.suitability.reasonKey === 'ownServers'
        ? '清单将该 AppID 标为不兼容，对局依赖游戏自有服务器。请确认当前版本是否新增了玩家托管的对局模式。'
        : '清单将该 AppID 标为不兼容。如实测结果有变化，请注明游戏版本及已验证的联机模式。')
    } else if (profile?.transport === 'PhotonPUN') {
      advice.push('清单为该 AppID 提供了 Photon PUN 方案。请确认当前使用 BepInEx 5，并核对实际对局是否采用 PUN 同步。')
    } else if (appId && !profile && name === '游戏兼容性') {
      advice.push('当前仓库清单尚未收录该 AppID。可通过对局诊断确认实际收发接口。')
    }
    const selected = get('联机接口')
    const source = ['Steam P2P', 'EOS P2P', 'Photon PUN 2'].includes(selected) ? selected :
      text + ' ' + ({ Steam: 'Steam P2P', EOS: 'EOS P2P', PhotonPUN: 'Photon PUN' }[profile?.transport] || '')
    if (/steam\s*(?:p2p|networking|sns)|SendP2PPacket|ReadP2PPacket/i.test(source)) tags.push('Steam P2P')
    if (/\beos\b|EOS_P2P|Epic\.OnlineServices/i.test(source)) tags.push('EOS P2P')
    if (/\bpun\s*2?\b|Photon\.Pun/i.test(source)) tags.push('Photon PUN')
    if (!game && !appId && !/游戏名\s*[:：]\s*\S/i.test(text))
      missing.push('游戏名称或 AppID')
  }
  if (name === '联机故障') {
    const stage = get('故障阶段') || text
    const multi = /互不可见|互相看不到|不同步|desync/i.test(stage)
    if (multi) tags.push('多人同步')
    guide = 'TUNNELS.md'
    if (tags.includes('Photon PUN')) {
      guide = 'PHOTON.md'
      advice.push('先区分加入房间失败和进房后同步异常。后者请对照房主与客机的 UDP 端口、房主地址和直连设置。')
    } else if (tags.includes('Steam P2P') || tags.includes('EOS P2P')) {
      if (multi) advice.push('核对所有玩家实际安装的模组版本，确认客机连接同一房主。按同一时段对照房主和每位客机的会话记录。')
      else if (/建房|监听/.test(stage)) advice.push('查看房主本次运行的 slb_status.txt，确认进程和时间匹配，再检查 tunnel.listen 是否出现。')
      else if (/延迟|丢包|断线/.test(stage)) advice.push('标出首次延迟或断线的时间，核对两端 slb.log 中会话是否在该时段中断或重连。')
      else advice.push('核对房主的 tunnel.listen 和两端的 steam.adapter.connections。该字段也统计 EOS 会话。')
    } else {
      guide = 'GUI.md#诊断和测试方案'
      advice.push('尚未识别联机接口。可在高级启动模式中启动诊断，进入实际对局后退出，查看 analysis.txt 的收发方法。')
    }
    if (!get('模组版本') && !/\bv?\d+\.\d+\.\d+/i.test(text)) missing.push('实际安装的模组版本')
    if (!get('人数与网络环境') && !/\d+\s*人|三人|双人|两人|局域网|vpn|端口映射/i.test(text)) missing.push('参与人数和组网方式')
    if (fields.has('联机过程和两端表现') && !get('联机过程和两端表现')) missing.push('双方操作和故障时间')
  } else if (name === '游戏兼容性') {
    guide = 'GUI.md#诊断和测试方案'
    advice.push('核对主程序和加载方式，再对照实际对局时的 analysis.txt 和 calls.log。仅加载某个网络模块无法确定同步方式。')
    if (/不兼容|部分支持|纠正/.test(get('兼容性结论')))
      advice.push('请区分游戏原有联机失败和启用桥接后失败。清单状态由维护者复核。')
    if (!get('实测依据或适配需求') && (fields.size || !body.trim())) missing.push('实测依据或适配需求')
  } else if (name === '管理器与安装') {
    const area = get('出错环节') || text
    if (/更新|updat/i.test(area)) {
      tags.push('更新')
      guide = 'GUI.md#程序更新'
      advice.push('请区分程序更新与清单更新。程序更新需核对代理、目录写入权限和文件占用，清单更新使用系统网络设置。')
    } else if (/安装|卸载|升级|崩溃|闪退|启动|crash|install/i.test(area)) {
      tags.push('安装方式')
      guide = 'INTEGRATIONS.md'
      advice.push('核对实际运行的 EXE、架构与加载方式。若启动后没有新日志，请先确认加载器是否启动。')
    } else if (/界面|快捷键|缩放|dpi/i.test(area)) {
      tags.push('界面')
      advice.push('界面问题可补充显示缩放、分辨率、界面语言及受影响区域的截图。')
    } else if (/诊断|导出/.test(area)) {
      tags.push('诊断')
      advice.push('请核对 bridge.mode 和状态文件更新时间，并区分本次诊断目录与导出 ZIP 中的报告。')
    } else advice.push('请核对实际游戏目录及主程序路径，并记录首次出现异常的操作。')
    if (!get('管理器版本') && !/\bv?\d+\.\d+\.\d+/i.test(text)) missing.push('管理器版本')
    if (!get('复现操作') && (!body.trim() || fields.has('复现操作'))) missing.push('复现步骤')
  } else if (name === '功能建议') {
    guide = ''
    advice.push('评估时会先核对使用场景、现有操作的限制和预期结果。可补充希望保留的默认行为。')
    if (!get('期望的行为') && (!body.trim() || fields.has('期望的行为'))) missing.push('期望的行为')
  } else if (name === '文档与翻译') {
    const translation = /翻译|语言|译文|translation/i.test(get('反馈内容') || text)
    guide = translation ? 'ARCHITECTURE.md#贡献翻译' : ''
    advice.push(translation ? '可对照当前语言文件，注明界面位置、语言和建议译文。' : '请核对文档所在分支与实际使用的版本，便于定位内容差异。')
    if (!get('文档位置或界面路径') && !body.trim()) missing.push('文档链接或界面路径')
  } else {
    guide = ''
    advice.push('暂时无法判断问题类型。可在标题中注明联机、兼容性、程序、建议或文档。')
    if (!body.trim()) missing.push('发生场景和预期结果')
  }
  if (missing.length) tags.push('待补充')
  const lines = ['**自动初筛**　' + tags.join(' · '), ...advice]
  if (missing.length) lines.push('**建议补充**　' + missing.join('、'))
  if (guide) lines.push('[查看相关指南](' + docs + guide + ')')
  lines.push('根据标题和正文匹配规则。编辑原帖会更新此评论。请勿公开账号、IP 或令牌。')
  return { tags, message: lines.join('\n\n') }
}

async function triage(github, context) {
  const api = github.rest.issues
  const repo = context.repo
  const target = { ...repo, issue_number: context.issue.number }
  const { data: issue } = await api.get(target)
  if (issue.pull_request || issue.state !== 'open' || issue.user.type !== 'User' || issue.locked) return
  const { tags, message } = analyze(issue)
  const current = new Set(issue.labels.map(l => l.name))
  const comments = await github.paginate(api.listComments, { ...target, per_page: 100 })
  const ours = comments.find(c => c.user?.login === 'github-actions[bot]' && c.body?.startsWith(marker + '\n'))
  const previous = ours?.body.match(/<!-- managed:([^<>]*) -->/)?.[1].split('|') || []
  const added = tags.filter(t => !current.has(t))
  if (added.length) {
    const catalog = await github.paginate(api.listLabelsForRepo, { ...repo, per_page: 100 })
    for (const name of added) {
      if (catalog.some(l => l.name === name)) continue
      try {
        await api.createLabel({ ...repo, name, color: labels[name] })
      } catch (error) {
        // Two newly opened issues may need the same label.
        if (error.status !== 422 || !error.response?.data?.errors?.some(e => e.code === 'already_exists')) throw error
      }
    }
    await api.addLabels({ ...target, labels: added })
  }
  // Only remove labels we actually added, even if a maintainer used a matching name.
  for (const name of previous) {
    if (Object.hasOwn(labels, name) && current.has(name) && !tags.includes(name)) {
      try { await api.removeLabel({ ...target, name }) }
      catch (error) { if (error.status !== 404) throw error }
    }
  }
  const managed = tags.filter(name => previous.includes(name) || added.includes(name))
  const body = marker + '\n<!-- managed:' + managed.join('|') + ' -->\n' + message
  if (!ours) await api.createComment({ ...target, body })
  else if (ours.body !== body) await api.updateComment({ ...repo, comment_id: ours.id, body })
}

module.exports = { analyze, triage }
