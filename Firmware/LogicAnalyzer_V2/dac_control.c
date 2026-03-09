/** @file dac_control.c
 *  @brief
 *
 *  @author turchenkov@gmail.com
 *  @bug
 *  @date 2026-02-23
 */
/*! file dac_control.c
 * Copyright (c) 2026-02-23 turchenkov@gmail.com
 * Permission is hereby granted, free of charge, to any person obtaining a copy of this software and
 * associated documentation files (the "Software"), to deal in the Software without restriction,
 * including without limitation the rights to use, copy, modify, merge, publish, distribute,
 * sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is
 * furnished to do so, subject to the following conditions:
 *
 * The above copyright notice and this permission notice shall be included in all copies or
 * substantial portions of the Software.
 *
 * THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED,
 * INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR
 * PURPOSE AND NONINFRINGEMENT.
 * IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR
 * OTHER LIABILITY,  WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR
 * IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
*/

#include "pico/binary_info.h"
#include "hardware/i2c.h"
#include "dac_control.h"

#include "LogicAnalyzer_Board_Settings.h"
#include "mcp4728.h"

#if !defined(EXT_DAC)
#error "EXT_DAC must be defined!"
#endif

#define SDA_PIN 2
#define SCL_PIN 3

static const uint8_t I2C_ADDR = 0x60U;

static DAC_CONTROL_MODE_t dac_control_mode = DAC_CONTROL_MODE_NOT_INIT;

static bool led_pin_control_disabled = false;

static inline uint32_t mV2unit(uint32_t mV) {
    return (mV * 4096U) / (2048U * 4U);
}

static inline uint32_t unit2mV(uint32_t u) {
    return ((2048U * u * 4) / 4096U);
}

static uint32_t dac_tmp[4] =  {5000U, 5000U, 5000U, 5000U};


static inline void level_shifter_oe(void)
{
    gpio_put(EXT_DAC_CTRL_PIN, 1);      // LED on, TXB off, SN74 on
}
#define led_on level_shifter_oe

static inline void txb_oe(void)
{
    gpio_put(EXT_DAC_CTRL_PIN, 0);      // LED off, TXB on, SN74 off
}
#define led_off txb_oe

/* */
static void dac_setup()
{
    readRegisters();
    selectVref(INTERNAL_2_048V, INTERNAL_2_048V, INTERNAL_2_048V, INTERNAL_2_048V);
    selectGain(X1, X1, X1, X1);
    selectPowerDown(NORMAL, NORMAL, NORMAL, NORMAL);
    analogWrite(0, 0, 0, 0, false);

    readRegisters();
    for (uint8_t i = 0; i < 4; i++) {
        dac_tmp[i] = unit2mV(getDACData_ch(i));
    }
}


/* */
void dac_control_init_all()
{
    dac_control_input_mode();
    wire_ = newWire(I2C_ADDR);
    dac_control_dac_mode();
    dac_setup();
    dac_control_input_mode();
}

/* */
void dac_led_pin_disable_control(void)
{
    led_pin_control_disabled = true;
}

/* */
void dac_led_pin_enable_control(void)
{
    led_pin_control_disabled = false;
}

/* */
void dac_control_dac_mode()
{

    i2c_init(i2c1, 100 * 1000);
    gpio_set_function(SDA_PIN, GPIO_FUNC_I2C);
    gpio_set_function(SCL_PIN, GPIO_FUNC_I2C);
    gpio_pull_up(SDA_PIN);
    gpio_pull_up(SCL_PIN);
    txb_oe();
    // Make the I2C pins available to picotool
    bi_decl(bi_2pins_with_func(SDA_PIN, SCL_PIN, GPIO_FUNC_I2C));
    dac_control_mode = DAC_CONTROL_MODE_I2C;
    sleep_ms(1U);
}

/* */
void dac_control_input_mode()
{
    // init led pin as output
    gpio_set_dir(EXT_DAC_CTRL_PIN, GPIO_OUT);
    level_shifter_oe();
    gpio_set_function(EXT_DAC_CTRL_PIN, GPIO_FUNC_SIO);

    // init GPIO 2 and 3 as inputs
    gpio_init(SDA_PIN);
    gpio_init(SCL_PIN);

    dac_control_mode = DAC_CONTROL_MODE_GPIO_IN;
}

/* */
void dac_control_set_dac_out(const dac_t* dac)
{
    assert(dac != NULL);
    dac_control_dac_mode();

    analogWrite(mV2unit(dac->volts[0]),
                mV2unit(dac->volts[1]),
                mV2unit(dac->volts[2]),
                mV2unit(dac->volts[3]), false);

    readRegisters();
    for (uint8_t i = 0; i < 4; i++) {
        dac_tmp[i] = unit2mV(getDACData_ch(i));
    }

    dac_control_input_mode();
}

/* */
void dac_control_read_dac_out(dac_t* dac)
{
    assert(dac != NULL);
    dac_control_dac_mode();

    // read the chip
    readRegisters();
    for (uint8_t i = 0; i < 4; i++) {
        dac_tmp[i] = unit2mV(getDACData_ch(i));
    }
    dac->volts[0] = dac_tmp[0];
    dac->volts[1] = dac_tmp[1];
    dac->volts[2] = dac_tmp[2];
    dac->volts[3] = dac_tmp[3];

    dac_control_input_mode();
}

/* */
void dac_led_on()
{
    if (!led_pin_control_disabled) {
        led_on();
    }
}

/* */
void dac_led_off()
{
    if (!led_pin_control_disabled) {
        led_off();
    }
}

/************************************** End of the file *******************************************/
