import assert from 'node:assert/strict';
import { test } from 'node:test';
import { click, load, react, text, window } from './dom.ts';

test('a second send is ignored while one is out, and a failure is explained until the next send', async () => {
  const { useSend } = await load('/src/useSend.ts');
  const { GatewayError } = await load('@sailfold/shared/client');
  let started = 0;
  let fail!: (cause: Error) => void;
  const results: Promise<boolean>[] = [];
  function Sender() {
    const { run, busy, problem } = useSend();
    const send = () =>
      results.push(
        run(
          () =>
            new Promise((_, reject) => {
              started++;
              fail = reject;
            }),
          (cause: string) => `Not saved. ${cause}`,
        ),
      );
    return react.createElement(
      react.Fragment,
      null,
      react.createElement('button', { onClick: send }, 'Send'),
      react.createElement('p', null, busy ? 'Sending' : problem),
    );
  }
  const client = await import('react-dom/client');
  const root = client.createRoot(window.document.getElementById('root')!);
  await react.act(async () => root.render(react.createElement(Sender)));
  const button = window.document.querySelector('button')!;

  await react.act(async () => {
    button.click();
    button.click();
  });
  assert.equal(started, 1);
  assert.equal(await results[1], false);
  assert.match(text(), /Sending/);

  await react.act(async () => fail(new GatewayError('The Gateway refused it.')));
  assert.equal(await results[0], false);
  assert.match(text(), /Not saved\. The Gateway refused it\./);

  await click('Send');
  assert.equal(started, 2);
  assert.doesNotMatch(text(), /Not saved/);
  await react.act(async () => root.unmount());
});
