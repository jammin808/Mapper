// A stale link (no answer for 4 s) that hears the node again is live at once: keys light again, the status is OK. On fake timers,
// in its own file so its clock is its own.
import test from 'node:test'
import assert from 'node:assert/strict'
import { InstanceStatus } from '@companion-module/base'
import { boot } from './harness.ts'
import { advance, fakeChannels, settle } from './fake-channel.ts'
import { copy, fixture } from './fake-node.ts'

void test('a stale link that hears the node again is live at once', async (t) => {
	t.mock.timers.enable({ apis: ['setTimeout', 'setInterval', 'Date'], now: 1_760_000_000_000 })
	const { factory, opened } = fakeChannels()
	const m = await boot({ host: '10.0.0.5', port: 9940 }, {}, { factory, random: () => 0.5 })
	try {
		const ch = opened[0]
		assert.ok(ch)
		ch.events.open({})
		await settle()
		ch.ok('HELLO')
		await settle()
		await advance(t.mock.timers, 4250, 250)
		assert.equal(m.instance.link(), 'stale')
		ch.pong(Date.now())
		await settle()
		assert.equal(m.instance.link(), 'live')
		assert.equal(m.host.status?.status, InstanceStatus.Ok)
	} finally {
		await m.stop()
	}
})

void test('on a stale link the BLACKOUT and FREEZE keys are out, and a press asks for ON', async (t) => {
	t.mock.timers.enable({ apis: ['setTimeout', 'setInterval', 'Date'], now: 1_760_000_000_000 })
	const { factory, opened } = fakeChannels()
	const m = await boot({ host: '10.0.0.5', port: 9940 }, {}, { factory, random: () => 0.5 })
	try {
		const ch = opened[0]
		assert.ok(ch)
		ch.events.open({})
		await settle()
		ch.ok('HELLO')
		const state = copy(fixture('state.json')) as { air: { blackout: boolean; frozen: boolean } }
		Object.assign(state.air, { blackout: true, frozen: true })
		ch.say('STATE ' + JSON.stringify(state))
		await settle()
		const asked = async (actionId: string, verb: string): Promise<string | undefined> => {
			const press = m.press(actionId, {})
			await settle()
			const line = ch.sent.findLast((l) => l.includes(` ${verb} `))
			ch.ok(verb)
			await press
			return line?.split(' ').slice(1).join(' ')
		}
		assert.equal(await asked('blackout_toggle', 'BLACKOUT'), 'BLACKOUT OFF')
		await advance(t.mock.timers, 4250, 250)
		assert.equal(m.instance.link(), 'stale')
		assert.equal(await asked('blackout_toggle', 'BLACKOUT'), 'BLACKOUT ON')
		await advance(t.mock.timers, 4250, 250)
		assert.equal(await asked('freeze_toggle', 'FREEZE'), 'FREEZE ON')
	} finally {
		await m.stop()
	}
})
