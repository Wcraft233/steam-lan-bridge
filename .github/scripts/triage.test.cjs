'use strict'
const { test } = require('node:test')
const assert = require('node:assert/strict')
const { analyze, triage } = require('./triage.cjs')

const form = fields => Object.entries(fields).map(([k, v]) => '### ' + k + '\r\n\r\n' + v).join('\r\n\r\n')
const session = {
  '游戏名称或 Steam AppID': '123456',
  '联机接口': 'EOS P2P',
  '故障阶段': '多人互不可见',
  '模组版本': 'v1.0.0',
  '人数与网络环境': '_No response_'
}

test('headings do not imply Steam, empty fields and additional evidence are recognized', () => {
  const result = analyze({ title: '连接异常', body: form(session) }, [])
  assert.deepEqual(result.tags, ['联机故障', 'EOS P2P', '多人同步', '待补充'])
  assert.match(result.message, /参与人数/)
  assert.doesNotMatch(result.message, /Steam P2P/)
  assert.deepEqual(analyze({ title: '[程序] 下载不了', body: form({
    '出错环节': '程序更新或清单更新', '管理器版本': 'v2.0.0'
  }) }).tags, ['管理器与安装', '更新'])
})

test('catalog evidence is separate from the reporter’s selected protocol', () => {
  const games = [{ appId: '123456', transport: 'PhotonPUN' }]
  const result = analyze({ title: '反馈', body: form(session) }, games)
  assert.ok(result.tags.includes('EOS P2P') && !result.tags.includes('Photon PUN'))
  assert.match(result.message, /BepInEx/)
  const incompatible = analyze({ title: '[兼容性] AppID 123456', body: '已复测' },
    [{ appId: '123456', suitability: { status: 'incompatible', reasonKey: 'ownServers' } }])
  assert.match(incompatible.message, /自有服务器/)
})

test('untrusted text, links and mentions are never reflected into the public reply', () => {
  const text = '@someone <img src="secret"> https://example.org/secret.zip'
  const result = analyze({ title: '[建议] ' + text, body: text })
  assert.deepEqual(result.tags, ['功能建议'])
  assert.doesNotMatch(result.message, /someone|secret|example\.org/)
  assert.deepEqual(analyze({ title: 'help', body: null }).tags, ['待分类', '待补充'])
})

test('edits update one bot reply, preserve manual labels and skip unchanged writes', async () => {
  const issue = { title: '[联机] 连接失败', body: form(session), user: { type: 'User' },
    labels: [{ name: 'bug' }, { name: 'EOS P2P' }], state: 'open' }
  const comments = [{ id: 1, user: { login: 'someone' }, body: '<!-- slb-issue-triage:v1 -->\n<!-- managed:bug -->' }]
  const labels = [...issue.labels]
  let writes = 0
  const issues = {
    get: () => ({ data: issue }),
    listComments: () => comments,
    listLabelsForRepo: () => labels,
    createLabel: ({ name, color }) => { assert.match(color, /^[0-9a-f]{6}$/); labels.push({ name }); writes++ },
    addLabels: ({ labels }) => { issue.labels.push(...labels.map(name => ({ name }))); writes++ },
    removeLabel: ({ name }) => { issue.labels = issue.labels.filter(l => l.name !== name); writes++ },
    createComment: ({ body }) => { comments.push({ body, id: 2, user: { login: 'github-actions[bot]' } }); writes++ },
    updateComment: ({ comment_id, body }) => { assert.equal(comment_id, 2); comments[1].body = body; writes++ }
  }
  const run = () => triage({ rest: { issues }, paginate: fn => fn() }, { repo: {}, issue: { number: 1 } })
  await run()
  assert.match(comments[1].body, /待补充/)
  issue.body = form({ ...session, '联机接口': 'Photon PUN 2', '人数与网络环境': '三人' })
  await run()
  assert.equal(comments.length, 2)
  assert.match(comments[1].body, /UDP/)
  assert.doesNotMatch(comments[1].body, /待补充/)
  assert.deepEqual(issue.labels.map(l => l.name).sort(), ['EOS P2P', 'bug', 'Photon PUN', '联机故障', '多人同步'].sort())
  writes = 0
  await run()
  issue.state = 'closed'
  issue.body = ''
  await run()
  assert.equal(writes, 0)
})
