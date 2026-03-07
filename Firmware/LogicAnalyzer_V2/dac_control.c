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

#if !defined(EXT_DAC)
#error "EXT_DAC must be defined!"
#endif

#define SDA_PIN 2
#define SCL_PIN 3

static bool led_pin_control_disabled = false;


//static uint32_t dac_tmp[4] =  {UINT32_MAX, UINT32_MAX, UINT32_MAX, UINT32_MAX};
static uint32_t dac_tmp[4] =  {5000U, 5000U, 5000U, 5000U};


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
void dac_control_init()
{
    gpio_init(EXT_DAC_CTRL_PIN);
    gpio_put(EXT_DAC_CTRL_PIN, 0);
    gpio_set_dir(EXT_DAC_CTRL_PIN, GPIO_OUT);
    gpio_set_function(EXT_DAC_CTRL_PIN, GPIO_FUNC_SIO);
}

/* */
void dac_control_dac_mode()
{
    // gpio
    gpio_put(EXT_DAC_CTRL_PIN, 0);
    // i2c

    i2c_init(i2c_default, 400 * 1000);
    gpio_set_function(SDA_PIN, GPIO_FUNC_I2C);
    gpio_set_function(SCL_PIN, GPIO_FUNC_I2C);
    gpio_pull_up(SDA_PIN);
    gpio_pull_up(SCL_PIN);
    // Make the I2C pins available to picotool
    bi_decl(bi_2pins_with_func(SDA_PIN, SCL_PIN, GPIO_FUNC_I2C));
    sleep_ms(1U);
}

/* */
void dac_control_input_mode()
{
    gpio_put(EXT_DAC_CTRL_PIN, 1);
    i2c_deinit(i2c_default);
    dac_control_init();
}

/* */
void dac_control_set_dac_out(const dac_t* dac)
{
    assert(dac != NULL);
    //dac_control_dac_mode();

    dac_tmp[0] = dac->volts[0];
    dac_tmp[1] = dac->volts[1];
    dac_tmp[2] = dac->volts[2];
    dac_tmp[3] = dac->volts[3];

    //dac_control_input_mode();
}

/* */
void dac_control_read_dac_out(dac_t* dac)
{
    assert(dac != NULL);
    dac->volts[0] = dac_tmp[0];
    dac->volts[1] = dac_tmp[1];
    dac->volts[2] = dac_tmp[2];
    dac->volts[3] = dac_tmp[3];

    //dac_control_dac_mode();

    //dac_control_input_mode();
}

/* */
void dac_led_init()
{
    led_pin_control_disabled = false;
    dac_control_input_mode();
}

/*
    If LED is ON, the level shifter is enabled and GPIO2 and GPIO3 are inputs
*/
void dac_led_on()
{
    if (!led_pin_control_disabled) {
        dac_control_input_mode();
        gpio_put(EXT_DAC_CTRL_PIN, 1);
    }
}

/*
    If LED is OFF, the level shifter is disabled and GPIO2 and GPIO3 are
    either outputs having 1 OR I2C pins
*/
void dac_led_off()
{
    if (!led_pin_control_disabled) {
        dac_control_dac_mode();
        gpio_put(EXT_DAC_CTRL_PIN, 0);
    }
}

/************************************** End of the file *******************************************/
