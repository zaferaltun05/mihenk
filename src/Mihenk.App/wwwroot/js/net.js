// The network section: test, devices and ports.
import { L } from './core.js';
import { test } from './internet.js';
import { devices, ports } from './network.js';

export const views = () => [['test', L('Ağ testi', 'Network test')], ['devices', L('Cihazlar', 'Devices')], ['ports', L('Portlar', 'Ports')]];
export const mount = (root, view, tools) => ({ test, devices, ports })[view](root, tools);
